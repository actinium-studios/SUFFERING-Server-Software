#!/usr/bin/env python3
"""
Turns api/api.yaml (the one description of the modding API) into everything the
editors need:

  generated/blocks.js      Blockly block definitions
  generated/generators.js  Blockly -> Lua code generators
  generated/toolbox.json   the block palette (your blocks plus Blockly's built-in ones)
  generated/api.lua        type stubs for VS Code (Lua Language Server)
  generated/snippets.json  VS Code snippets (one per event)

Usage:
  python3 tools/gen_blockly.py                       # api/api.yaml -> generated/
  python3 tools/gen_blockly.py --api other.yaml --out some/dir

Needs Python 3.9+ and PyYAML  (pip install pyyaml  or  sudo apt install python3-yaml).
Never edit the generated files by hand; change api/api.yaml and run this again.
"""

import argparse
import json
import re
import sys
from pathlib import Path

try:
    import yaml
except ImportError:
    sys.exit("This script needs PyYAML:  pip install pyyaml   (or: sudo apt install python3-yaml)")

HEADER = "AUTO-GENERATED from api/api.yaml by tools/gen_blockly.py. Do not edit by hand."

BUILTIN_TYPES = {"String", "Number", "Boolean", "Any"}
LUA_TYPES = {"String": "string", "Number": "number", "Boolean": "boolean", "Any": "any"}
LUA_DEFAULTS = {"String": '""', "Number": "0", "Boolean": "false"}

EVENT_COLOUR = 45
FALLBACK_COLOUR = 210

PLACEHOLDER = re.compile(r"\{(\w+)\}")


class ApiError(Exception):
    pass


# --------------------------------------------------------------------------- helpers

def is_list(t):
    return t.endswith("[]")


def base_type(t):
    return t[:-2] if is_list(t) else t


def blockly_check(t):
    """The Blockly connection type check for an API type (None = accepts anything)."""
    if t == "Any":
        return None
    return "Array" if is_list(t) else t


def lua_type(t):
    base = LUA_TYPES.get(base_type(t), base_type(t))
    return base + "[]" if is_list(t) else base


def lua_default(t):
    """What the generated code uses when a socket is left empty."""
    return LUA_DEFAULTS.get(t, "nil")


def ident(s):
    return re.sub(r"\W", "_", s)


def js(value):
    """A JavaScript literal (JSON is valid JavaScript)."""
    return json.dumps(value, ensure_ascii=False)


def doc_lines(text):
    return [("---" + (" " + line if line else "")) for line in str(text).strip().splitlines()]


def require(cond, where, message):
    if not cond:
        raise ApiError(f"{where}: {message}")


# --------------------------------------------------------------------------- loading / validation

def load_api(path):
    try:
        raw = yaml.safe_load(Path(path).read_text(encoding="utf-8"))
    except FileNotFoundError:
        raise ApiError(f"{path}: file not found")
    except yaml.YAMLError as ex:
        raise ApiError(f"{path}: {ex}")

    require(isinstance(raw, dict), path, "the file must contain a mapping")

    api = {
        "categories": raw.get("categories") or {},
        "types": raw.get("types") or {},
        "events": raw.get("events") or [],
        "functions": raw.get("functions") or [],
    }

    known = set(BUILTIN_TYPES) | set(api["types"])

    def check_type(t, where):
        require(isinstance(t, str), where, "type must be a string")
        require(base_type(t) in known, where, f"unknown type '{t}' (known: {', '.join(sorted(known))})")

    def check_args(args, where):
        seen = set()
        for a in args:
            require(isinstance(a, dict) and "name" in a and "type" in a, where, "each arg needs a name and a type")
            require(a["name"] not in seen, where, f"duplicate arg '{a['name']}'")
            seen.add(a["name"])
            check_type(a["type"], f"{where} arg '{a['name']}'")

    for cat, hue in api["categories"].items():
        require(isinstance(hue, (int, float)), f"categories.{cat}", "the colour must be a hue number (0-360)")

    names = set()
    for ev in api["events"]:
        where = f"event '{ev.get('name', '?')}'"
        require("name" in ev and "message" in ev, where, "needs a name and a message")
        require(ev["name"] not in names, where, "duplicate event name")
        names.add(ev["name"])
        ev.setdefault("args", [])
        check_args(ev["args"], where)

    names = set()
    for fn in api["functions"]:
        where = f"function '{fn.get('name', '?')}'"
        require("name" in fn and "message" in fn, where, "needs a name and a message")
        require(fn["name"] not in names, where, "duplicate function name")
        require(fn["name"].count(".") <= 1, where, "only one level of namespace is supported (game.broadcast)")
        names.add(fn["name"])
        fn.setdefault("args", [])
        fn.setdefault("category", "Utility")
        check_args(fn["args"], where)
        if "returns" in fn:
            check_type(fn["returns"], f"{where} returns")

    for tname, t in api["types"].items():
        t = api["types"][tname] = t or {}
        t.setdefault("fields", [])
        t.setdefault("methods", [])
        t.setdefault("category", tname)
        for f in t["fields"]:
            where = f"type {tname} field '{f.get('name', '?')}'"
            require("name" in f and "type" in f and "message" in f, where, "needs a name, a type and a message")
            check_type(f["type"], where)
        for m in t["methods"]:
            where = f"type {tname} method '{m.get('name', '?')}'"
            require("name" in m and "message" in m, where, "needs a name and a message")
            m.setdefault("args", [])
            check_args(m["args"], where)
            if "returns" in m:
                check_type(m["returns"], f"{where} returns")

    return api


# --------------------------------------------------------------------------- blocks

def category_colour(api, name):
    return api["categories"].get(name, FALLBACK_COLOUR)


def build_message(message, inputs, where):
    """
    Turns 'send {text} to {who}' into ('send %1 to %2', [input_value args]).
    `inputs` is an ordered list of (arg_name, type). Every input must be used exactly once.
    """
    by_name = dict(inputs)
    order = []

    def sub(match):
        name = match.group(1)
        require(name in by_name, where, f"message uses {{{name}}} but there is no such argument")
        require(name not in order, where, f"message uses {{{name}}} more than once")
        order.append(name)
        return f"%{len(order)}"

    text = PLACEHOLDER.sub(sub, message.replace("%", "%%"))
    missing = [n for n, _ in inputs if n not in order]
    require(not missing, where, "message never uses " + ", ".join("{" + m + "}" for m in missing))

    args0 = []
    for name in order:
        entry = {"type": "input_value", "name": name.upper()}
        check = blockly_check(by_name[name])
        if check is not None:
            entry["check"] = check
        args0.append(entry)
    return text, args0


class Gen:
    """Collects blocks, generator code and toolbox entries."""

    def __init__(self, api):
        self.api = api
        self.blocks = []        # Blockly JSON block definitions
        self.generators = []    # JavaScript source chunks
        self.palette = {}       # category -> list of toolbox block entries
        self.reserved = {"log", "events"}

    # ---- toolbox helpers

    def add_to_palette(self, category, btype, inputs=()):
        entry = {"kind": "block", "type": btype}
        shadows = {}
        for name, t in inputs:
            if t == "String":
                shadows[name.upper()] = {"shadow": {"type": "text", "fields": {"TEXT": ""}}}
            elif t == "Number":
                shadows[name.upper()] = {"shadow": {"type": "math_number", "fields": {"NUM": 0}}}
        if shadows:
            entry["inputs"] = shadows
        self.palette.setdefault(category, []).append(entry)

    # ---- events

    def event(self, ev):
        name = ev["name"]
        btype = f"mod_on_{ident(name)}"
        colour = EVENT_COLOUR
        self.blocks.append({
            "type": btype,
            "message0": ev["message"].replace("%", "%%"),
            "message1": "%1",
            "args1": [{"type": "input_statement", "name": "DO"}],
            "colour": colour,
            "tooltip": ev.get("description", ""),
            "helpUrl": "",
        })

        params = ", ".join(a["name"] for a in ev["args"])
        head = f'events.on("{name}", function({params})\n'
        self.generators.append(
            f"luaGenerator.forBlock[{js(btype)}] = function (block, generator) {{\n"
            f"  const body = generator.statementToCode(block, 'DO');\n"
            f"  return {js(head)} + body + 'end)\\n';\n"
            f"}};\n"
        )
        self.add_to_palette("Events", btype)

        # One reporter block per event argument ("player", "reason", ...)
        for a in ev["args"]:
            self.reserved.add(a["name"])
            rtype = f"mod_arg_{ident(name)}_{ident(a['name'])}"
            block = {
                "type": rtype,
                "message0": a["name"].replace("_", " "),
                "output": blockly_check(a["type"]),
                "colour": colour,
                "tooltip": f"The {a['name'].replace('_', ' ')} from the '{ev['message']}' block. "
                           f"Only works inside that block.",
                "helpUrl": "",
            }
            self.blocks.append(block)
            self.generators.append(
                f"luaGenerator.forBlock[{js(rtype)}] = function (block, generator) {{\n"
                f"  return [{js(a['name'])}, Order.ATOMIC];\n"
                f"}};\n"
            )
            self.add_to_palette("Events", rtype)

    # ---- callable things (functions, type methods, type fields)

    def callable_block(self, *, btype, category, message, description, args, returns,
                       callee=None, method=None, self_type=None, field=None):
        """
        callee: "game.broadcast"            -> game.broadcast(a, b)
        method: "kick" with self_type       -> obj:kick(a, b)
        field:  "id" with self_type         -> obj.id      (no args, value only)
        """
        where = btype
        inputs = []
        if self_type is not None:
            inputs.append(("self", self_type))
        inputs += [(a["name"], a["type"]) for a in args]

        text, args0 = build_message(message, inputs, where)

        block = {"type": btype, "message0": text}
        if args0:
            block["args0"] = args0
        if returns is not None:
            block["output"] = blockly_check(returns)
        else:
            block["previousStatement"] = None
            block["nextStatement"] = None
        block["colour"] = category_colour(self.api, category)
        block["tooltip"] = description or ""
        block["helpUrl"] = ""
        self.blocks.append(block)

        # ---- generator
        lines = [f"luaGenerator.forBlock[{js(btype)}] = function (block, generator) {{"]
        arg_vars = []
        for name, t in inputs:
            var = "arg_" + ident(name)
            if name == "self":
                fallback = "(nil)"          # nil:method() would be a syntax error
                order = "Order.HIGH"
            else:
                fallback = lua_default(t)
                order = "Order.NONE"
            lines.append(
                f"  const {var} = generator.valueToCode(block, {js(name.upper())}, {order}) || {js(fallback)};"
            )
            arg_vars.append((name, var))

        call_args = [v for n, v in arg_vars if n != "self"]
        joined = " + ', ' + ".join(call_args)

        if field is not None:
            code = f"arg_self + {js('.' + field)}"
        else:
            open_paren = (js(callee + "(") if callee else f"arg_self + {js(':' + method + '(')}")
            code = open_paren + (" + " + joined if call_args else "") + " + ')'"

        if returns is not None:
            lines.append(f"  return [{code}, Order.HIGH];")
        else:
            lines.append(f"  return {code} + '\\n';")
        lines.append("};\n")
        self.generators.append("\n".join(lines))

        self.add_to_palette(category, btype, inputs if self_type is None else inputs[1:])

    def function(self, fn):
        top = fn["name"].split(".")[0]
        self.reserved.add(top)
        self.callable_block(
            btype=f"mod_{ident(fn['name'])}",
            category=fn["category"],
            message=fn["message"],
            description=fn.get("description"),
            args=fn["args"],
            returns=fn.get("returns"),
            callee=fn["name"],
        )

    def type_members(self, tname, t):
        for f in t["fields"]:
            self.callable_block(
                btype=f"mod_{tname}_{ident(f['name'])}",
                category=t["category"],
                message=f["message"],
                description=f.get("description"),
                args=[],
                returns=f["type"],
                self_type=tname,
                field=f["name"],
            )
        for m in t["methods"]:
            self.callable_block(
                btype=f"mod_{tname}_{ident(m['name'])}",
                category=t["category"],
                message=m["message"],
                description=m.get("description"),
                args=m["args"],
                returns=m.get("returns"),
                self_type=tname,
                method=m["name"],
            )


# --------------------------------------------------------------------------- toolbox

def builtin_categories():
    def b(t, **inputs):
        entry = {"kind": "block", "type": t}
        if inputs:
            entry["inputs"] = inputs
        return entry

    num = lambda n: {"shadow": {"type": "math_number", "fields": {"NUM": n}}}

    return [
        {"kind": "category", "name": "Logic", "categorystyle": "logic_category", "contents": [
            b("controls_if"), b("logic_compare"), b("logic_operation"), b("logic_negate"),
            b("logic_boolean"), b("logic_null"), b("logic_ternary"),
        ]},
        {"kind": "category", "name": "Loops", "categorystyle": "loop_category", "contents": [
            b("controls_repeat_ext", TIMES=num(10)), b("controls_whileUntil"),
            b("controls_for", FROM=num(1), TO=num(10), BY=num(1)),
            b("controls_forEach"), b("controls_flow_statements"),
        ]},
        {"kind": "category", "name": "Math", "categorystyle": "math_category", "contents": [
            b("math_number"), b("math_arithmetic"), b("math_single"), b("math_round"),
            b("math_modulo"), b("math_constrain"), b("math_random_int", FROM=num(1), TO=num(100)),
            b("math_random_float"),
        ]},
        {"kind": "category", "name": "Text", "categorystyle": "text_category", "contents": [
            b("text"), b("text_join"), b("text_length"), b("text_isEmpty"),
            b("text_indexOf"), b("text_charAt"), b("text_print"),
        ]},
        {"kind": "category", "name": "Lists", "categorystyle": "list_category", "contents": [
            b("lists_create_empty"), b("lists_create_with"), b("lists_length"), b("lists_isEmpty"),
            b("lists_indexOf"), b("lists_getIndex"), b("lists_setIndex"),
        ]},
        {"kind": "category", "name": "Variables", "categorystyle": "variable_category", "custom": "VARIABLE"},
        {"kind": "category", "name": "Functions", "categorystyle": "procedure_category", "custom": "PROCEDURE"},
    ]


def build_toolbox(api, gen):
    contents = []

    def add(name, colour):
        if gen.palette.get(name):
            contents.append({"kind": "category", "name": name, "colour": str(colour),
                             "contents": gen.palette[name]})

    add("Events", EVENT_COLOUR)

    done = set()
    for name, hue in api["categories"].items():
        add(name, hue)
        done.add(name)
    # Categories used by blocks but not declared in 'categories'
    for name in gen.palette:
        if name != "Events" and name not in done:
            add(name, FALLBACK_COLOUR)

    contents.append({"kind": "sep"})
    contents.extend(builtin_categories())
    return {"kind": "categoryToolbox", "contents": contents}


# --------------------------------------------------------------------------- LuaLS stubs

def build_stubs(api):
    out = ["---@meta", f"-- {HEADER}", ""]

    # Types
    for tname, t in api["types"].items():
        out.append(f"---@class {tname}")
        for f in t["fields"]:
            desc = f" {f['description']}" if f.get("description") else ""
            out.append(f"---@field {f['name']} {lua_type(f['type'])}{desc}")
        out.append(f"local {tname} = {{}}")
        out.append("")
        for m in t["methods"]:
            out += doc_lines(m.get("description", ""))
            for a in m["args"]:
                out.append(f"---@param {a['name']} {lua_type(a['type'])}")
            if m.get("returns"):
                out.append(f"---@return {lua_type(m['returns'])}")
            params = ", ".join(a["name"] for a in m["args"])
            out.append(f"function {tname}:{m['name']}({params}) end")
            out.append("")

    # events.on with one overload per event
    out.append("events = {}")
    out.append("")
    for ev in api["events"]:
        params = ", ".join(f"{a['name']}: {lua_type(a['type'])}" for a in ev["args"])
        out.append(f'---@overload fun(name: "{ev["name"]}", handler: fun({params}))')
    out += doc_lines("Runs your function when the named event happens.")
    out.append("---@param name string")
    out.append("---@param handler function")
    out.append("function events.on(name, handler) end")
    out.append("")

    # Events, documented
    if api["events"]:
        out.append("-- Events:")
        for ev in api["events"]:
            args = ", ".join(a["name"] for a in ev["args"])
            desc = f" {ev['description']}" if ev.get("description") else ""
            out.append(f"--   {ev['name']}({args}){desc}")
        out.append("")

    # Functions, grouped by namespace
    namespaces = []
    for fn in api["functions"]:
        if "." in fn["name"]:
            ns = fn["name"].split(".")[0]
            if ns not in namespaces:
                namespaces.append(ns)
    for ns in namespaces:
        out.append(f"{ns} = {{}}")
    if namespaces:
        out.append("")

    for fn in api["functions"]:
        out += doc_lines(fn.get("description", ""))
        for a in fn["args"]:
            out.append(f"---@param {a['name']} {lua_type(a['type'])}")
        if fn.get("returns"):
            ret = lua_type(fn["returns"])
            # Functions that look things up may find nothing
            if not is_list(fn["returns"]) and fn["returns"] in api["types"]:
                ret += "?"
            out.append(f"---@return {ret}")
        params = ", ".join(a["name"] for a in fn["args"])
        out.append(f"function {fn['name']}({params}) end")
        out.append("")

    return "\n".join(out).rstrip() + "\n"


# --------------------------------------------------------------------------- VS Code snippets

def build_snippets(api):
    snippets = {}
    for ev in api["events"]:
        params = ", ".join(a["name"] for a in ev["args"])
        snippets[f"on {ev['name']}"] = {
            "prefix": [f"on_{ev['name']}"],
            "body": [f'events.on("{ev["name"]}", function({params})', "\t$0", "end)"],
            "description": ev.get("description", ""),
        }
    return snippets


# --------------------------------------------------------------------------- output

def main():
    ap = argparse.ArgumentParser(description="Generate Blockly blocks and LuaLS stubs from the mod API definition.")
    ap.add_argument("--api", default="api/api.yaml", help="API definition (default: api/api.yaml)")
    ap.add_argument("--out", default="generated", help="output folder (default: generated)")
    args = ap.parse_args()

    try:
        api = load_api(args.api)
        gen = Gen(api)
        for ev in api["events"]:
            gen.event(ev)
        for fn in api["functions"]:
            gen.function(fn)
        for tname, t in api["types"].items():
            gen.type_members(tname, t)
        toolbox = build_toolbox(api, gen)
        stubs = build_stubs(api)
        snippets = build_snippets(api)
    except ApiError as ex:
        sys.exit(f"error: {ex}")

    out = Path(args.out)
    out.mkdir(parents=True, exist_ok=True)

    blocks_js = (
        f"// {HEADER}\n"
        "import * as Blockly from 'blockly';\n\n"
        "Blockly.common.defineBlocksWithJsonArray(\n"
        f"{json.dumps(gen.blocks, indent=2, ensure_ascii=False)}\n"
        ");\n"
    )

    generators_js = (
        f"// {HEADER}\n"
        "import { luaGenerator, Order } from 'blockly/lua';\n\n"
        "// Keep Blockly's own variable names from colliding with the mod API.\n"
        f"luaGenerator.addReservedWords({js(','.join(sorted(gen.reserved)))});\n\n"
        + "\n".join(gen.generators)
    )

    (out / "blocks.js").write_text(blocks_js, encoding="utf-8")
    (out / "generators.js").write_text(generators_js, encoding="utf-8")
    (out / "toolbox.json").write_text(json.dumps(toolbox, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    (out / "api.lua").write_text(stubs, encoding="utf-8")
    (out / "snippets.json").write_text(json.dumps(snippets, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")

    print(f"Wrote {len(gen.blocks)} blocks, {len(api['events'])} events, "
          f"{len(api['functions'])} functions, {len(api['types'])} type(s) to {out}/")


if __name__ == "__main__":
    main()
    