# Adds hotkey actions to the "Arcade Hotkey" map, in both ArcadeInput.inputactions
# and the generated AdeInputControl.cs (which Unity would normally regenerate).
# Each new action is inserted after the anchor action. Running it again skips
# actions that already exist.
#
#   python Tools~/add_hotkeys.py
import json
import re
import uuid
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
ASSET = ROOT / "Assets/Input/ArcadeInput.inputactions"
CODE = ROOT / "Assets/Scripts/Compose/Input/AdeInputControl.cs"
ANCHOR = "External Tools"

# (action name, key, ctrl, alt, shift)
HOTKEYS = [
    ("Range Select Guided", "r", True, False, False),
    ("Jump To Selection", "j", True, False, False),
    ("Raw Data Edit", "e", True, False, False),
    ("Selected Arc Void", "q", False, True, False),
    ("Selected Arc Color", "w", False, True, False),
    ("Selected Arc Type Swap", "e", False, True, False),
    ("Selected Arc Type Cycle", "r", False, True, False),
    ("Middle Drag Mode", "d", False, True, False),
    ("One Features", "p", True, False, False),
]


def ident(name):
    return name.replace(" ", "")


def interactions(ctrl, alt, shift):
    flags = [f"needModifier{i}=true" for i, on in ((1, ctrl), (2, alt), (3, shift)) if on]
    return f"HotKey({','.join(flags)})" if flags else "HotKey"


def action_json(name):
    return {
        "name": name, "type": "Value", "id": str(uuid.uuid4()),
        "expectedControlType": "", "processors": "", "interactions": "", "initialStateCheck": True,
    }


def binding_jsons(name, key, ctrl, alt, shift):
    def part(n, path):
        return {"name": n, "id": str(uuid.uuid4()), "path": path, "interactions": "", "processors": "",
                "groups": "", "action": name, "isComposite": False, "isPartOfComposite": True}
    return [
        {"name": "Key With Modifiers", "id": str(uuid.uuid4()), "path": "KeyWithModifiers",
         "interactions": interactions(ctrl, alt, shift), "processors": "", "groups": "", "action": name,
         "isComposite": True, "isPartOfComposite": False},
        part("key", f"<Keyboard>/{key}"),
        part("modifier1", "<Keyboard>/ctrl"),
        part("modifier2", "<Keyboard>/alt"),
        part("modifier3", "<Keyboard>/shift"),
    ]


def dump_objects(objs, indent):
    # same layout Unity uses: 4-space indent, one key per line
    text = ",\n".join(json.dumps(o, indent=4, ensure_ascii=False) for o in objs)
    return "\n".join(indent + line for line in text.splitlines())


def main():
    asset_text = ASSET.read_text(encoding="utf-8")
    code = CODE.read_text(encoding="utf-8")
    data = json.loads(asset_text)
    hotmap = next(m for m in data["maps"] if m["name"] == "Arcade Hotkey")
    existing = {a["name"] for a in hotmap["actions"]}
    todo = [h for h in HOTKEYS if h[0] not in existing]
    if not todo:
        print("nothing to add")
        return

    actions = [action_json(h[0]) for h in todo]
    bindings = [b for h in todo for b in binding_jsons(*h)]

    # ---- .inputactions (re-serialized with Unity's 4-space layout)
    ai = next(i for i, a in enumerate(hotmap["actions"]) if a["name"] == ANCHOR)
    hotmap["actions"][ai + 1:ai + 1] = actions
    bi = max(i for i, b in enumerate(hotmap["bindings"]) if b["action"] == ANCHOR)
    hotmap["bindings"][bi + 1:bi + 1] = bindings
    ASSET.write_text(json.dumps(data, indent=4, ensure_ascii=False) + "\n", encoding="utf-8")

    # ---- generated C#: the embedded JSON uses doubled quotes
    def embed(objs, indent):
        return dump_objects(objs, indent).replace('"', '""')

    anchor_id = ident(ANCHOR)
    # action entry: insert after the anchor's action block
    m = re.search(r'\{\s*""name"": ""' + re.escape(ANCHOR) + r'"",\s*""type"".*?\n(\s*)\},\n', code, re.S)
    code = code[:m.end()] + embed(actions, " " * 16) + ",\n" + code[m.end():]
    # bindings: after the last binding part of the anchor
    last = None
    for mm in re.finditer(r'\{[^{}]*?""action"": ""' + re.escape(ANCHOR) + r'"",[^{}]*?\},\n', code, re.S):
        last = mm
    code = code[:last.end()] + embed(bindings, " " * 16) + ",\n" + code[last.end():]

    def after_line(code, pattern, make):
        mm = re.search(pattern, code)
        if mm is None:
            raise SystemExit(f"pattern not found: {pattern}")
        end = code.index("\n", mm.end()) + 1
        return code[:end] + "".join(make(h) for h in todo) + code[end:]

    code = after_line(code, rf'm_ArcadeHotkey_{anchor_id} = m_ArcadeHotkey\.FindAction',
                      lambda h: f'            m_ArcadeHotkey_{ident(h[0])} = m_ArcadeHotkey.FindAction("{h[0]}", throwIfNotFound: true);\n')
    code = after_line(code, rf'private readonly InputAction m_ArcadeHotkey_{anchor_id};',
                      lambda h: f'        private readonly InputAction m_ArcadeHotkey_{ident(h[0])};\n')
    code = after_line(code, rf'public InputAction @{anchor_id} => ',
                      lambda h: (f'            /// <summary>\n'
                                 f'            /// Provides access to the underlying input action "ArcadeHotkey/{ident(h[0])}".\n'
                                 f'            /// </summary>\n'
                                 f'            public InputAction @{ident(h[0])} => m_Wrapper.m_ArcadeHotkey_{ident(h[0])};\n'))
    for op in ("+=", "-="):
        code = after_line(code, rf'@{anchor_id}\.canceled {re.escape(op)} instance\.On{anchor_id};',
                          lambda h, op=op: "".join(
                              f'                @{ident(h[0])}.{ev} {op} instance.On{ident(h[0])};\n'
                              for ev in ("started", "performed", "canceled")))
    code = after_line(code, rf'void On{anchor_id}\(InputAction\.CallbackContext context\);',
                      lambda h: (f'            /// <summary>\n'
                                 f'            /// Method invoked when associated input action "{h[0]}" is either started, performed or canceled.\n'
                                 f'            /// </summary>\n'
                                 f'            void On{ident(h[0])}(InputAction.CallbackContext context);\n'))
    CODE.write_text(code, encoding="utf-8")
    print("added:", ", ".join(h[0] for h in todo))


if __name__ == "__main__":
    main()
