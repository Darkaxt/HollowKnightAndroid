"""Hollow Knight's Mods runtime, its main screen functions, the hero light and the bench list, complete and unchanged, plus
the bodies of EQUIP ANYWHERE and of the end of a rest. What they call in the game is modeled in HkMainScreenNativeModel.cs.
"""
from pathlib import Path
import argparse, re
p = argparse.ArgumentParser()
p.add_argument('output')
p.add_argument('--source-root', default=str(Path(__file__).resolve().parents[2]))
a = p.parse_args()
source, output = Path(a.source_root) / 'tools/hollow-knight-patches/src', Path(a.output)
MODEL = 'HkMainScreenModel'


def unit(relative):
    text = (source / relative).read_text(encoding='utf-8')
    text = text.replace('#if UNITY_ANDROID && !UNITY_EDITOR\n', '').replace('#endif\n', '')
    text = re.sub(r'^using .*;\n', '', text, flags=re.M)
    text = text.replace('namespace DualSouls.Mods.HollowKnight\n', 'namespace ' + MODEL + '\n')
    for engine in ('UnityEngine.', 'global::'):
        text = text.replace(engine, MODEL + '.')
    text = text.replace('DualSouls.Skins.HollowKnight.Runtime.', '')
    return text if 'namespace ' + MODEL in text else 'namespace ' + MODEL + ' {\n' + text + '\n}\n'


def cut(text, start, end):
    first = text.index(start)
    return text[first:text.index(end, first) + len(end)]


features = (source / 'mods/HollowKnightGameplayFeatures.cs').read_text(encoding='utf-8')
bench = [cut(features, '        internal static bool AtBench(PlayerData player) =>', ';\n'),
         cut(features, '        static void ClearRest(PlayerData player)', '\n        }\n'),
         cut(features, '        static void MaintainEquipAnywhere(PlayerData player, bool enabled)', '\n        }\n')]
parts = [unit('mods/HollowKnightModsRuntime.cs'), unit('mods/HollowKnightMainScreen.cs'),
         unit('dualsouls/HkStageHooks.cs'), unit('dualsouls/HkHeroLight.cs'),
         'namespace ' + MODEL + ' { static partial class HollowKnightGameplayFeatures {\n' + '\n'.join(bench) + '} }\n']
usings = ('System', 'System.Collections.Generic', 'System.IO', 'DualSouls.Mods', 'DualSouls.Mods.HollowKnight')
output.parent.mkdir(parents=True, exist_ok=True)
with open(output, 'w', encoding='utf-8', newline='\n') as file:
    file.write(''.join('using ' + name + ';\n' for name in usings) + '\n'.join(parts))
