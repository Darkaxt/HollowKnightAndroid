"""Bounded native stand-ins; full SS API/runtime and complete HK map bodies unchanged.
--source-root supports isolated original replay without replacing repository source.
"""
from pathlib import Path
import argparse, hashlib, json, re
p = argparse.ArgumentParser()
p.add_argument('output')
p.add_argument('--source-root', default=str(Path(__file__).resolve().parents[2]))
a = p.parse_args()
root, output = Path(a.source_root), Path(a.output)
sha = lambda b: hashlib.sha256(b).hexdigest()
parts, identities = [], []
for name in ('SilksongGameTweakApi.cs', 'SilksongModsRuntime.cs'):
    path = root / 'tools/silksong-patches/src/mods' / name
    text = path.read_text(encoding='utf-8')
    text = text.replace('#if UNITY_ANDROID && !UNITY_EDITOR', '').replace('#endif', '')
    text = text.replace('using UnityEngine;', 'using DualSouls.Mods.Silksong;')
    text = text.replace('namespace DualSouls.Mods.Silksong', 'namespace ModsRuntimeNativeModel')
    # Only compilation envelope changes; every class declaration/body is identical.
    original = path.read_text(encoding='utf-8')
    body = original[original.index('    public sealed class'):original.rfind('\n}')]
    assert body in text
    parts.append(re.sub(r'^using .*;\n', '', text, flags=re.M))
    identities.append({'source':str(path), 'source_sha256':sha(path.read_bytes()),
                       'complete_classes_sha256':sha(body.encode()), 'body_identical':True})
# Complete HK map/retirement bodies. Other feature/art dependencies are explicit stand-ins.
path = root / 'tools/hollow-knight-patches/src/mods/HollowKnightGameplayFeatures.cs'
source = path.read_text(encoding='utf-8')
def block(pattern, source=source):
    match = re.search(pattern, source, re.M)
    if not match: return None
    depth, end = 1, match.end()
    while depth:
        depth += (source[end] == '{') - (source[end] == '}')
        end += 1
    return source[match.start():end]
fields = source[source.index('        static PlayerData owner;'):source.index('        static bool benchOwned;')]
region_declaration = block(r'        sealed class MapRegionBaseline\s*\{')
hk = [fields, region_declaration]
# FAST TRANSITIONS: its complete fields and the expression-bodied fade time.
def transition_fields(source):
    return source[source.index('        internal static readonly SpeedRule Speed'):source.index('        static PlayerData owner;')]
speed_fields = transition_fields(source)
hk.append(speed_fields)
identities.append({'source':str(path), 'source_sha256':sha(path.read_bytes()),
                   'declaration':'fast transition fields', 'complete_declaration_sha256':sha(speed_fields.encode()),
                   'body_identical':True})
identities.append({'source':str(path), 'source_sha256':sha(path.read_bytes()),
                   'declaration':'map ownership fields', 'complete_declaration_sha256':sha(fields.encode()),
                   'body_identical':True})
if region_declaration is not None:
    identities.append({'source':str(path), 'source_sha256':sha(path.read_bytes()),
                       'declaration':'MapRegionBaseline',
                       'complete_declaration_sha256':sha(region_declaration.encode()), 'body_identical':True})
missing_methods = []
fade = re.search(r'^        internal static float FadeDelta\(\) => [^;]*;', source, re.M)
if fade is None:
    missing_methods.append('FadeDelta')
else:
    hk.append(fade.group())
    identities.append({'source':str(path), 'method':'FadeDelta', 'source_sha256':sha(path.read_bytes()),
                       'complete_body_sha256':sha(fade.group().encode()), 'body_identical':True})
for name in ('MaintainAutoMap','CaptureMapBaseline','RestoreMapBaseline','SetCurrentZoneMap',
             'RestorePlayerOwned','RestoreAll','BeginAuthoritativeMapUpdate','EndAuthoritativeMapUpdate',
             'BeforeAuthoritativeMapBoolSet','ApplyMapBaseline','CaptureMapRegions',
             'MaintainFastTransitions','RunRoomChange'):
    body = block(r'        (?:(?:public|internal) )?static (?:void|MapRegionBaseline) ' + name + r'\([^)]*\)\s*\{')
    if body is None:
        missing_methods.append(name)
        continue  # Original replay has no authority seams; never claim they executed.
    hk.append(body)
    identities.append({'source':str(path), 'method':name, 'source_sha256':sha(path.read_bytes()),
                       'complete_body_sha256':sha(body.encode()), 'body_identical':True})
parts.append('namespace ModsRuntimeNativeModel { internal static partial class HollowKnightGameplayFeatures {\n' + '\n'.join(hk) + '\n} }')
# GAME SPEED of both games, and Silksong's FAST TRANSITIONS: complete bodies too (#179).
def bodies(path, names):
    text = path.read_text(encoding='utf-8')
    found = []
    for name in names:
        body = block(r'        (?:(?:public|internal) )?(?:static )?(?:void|bool) ' + name + r'\([^)]*\)\s*\{', text)
        if body is None:
            missing_methods.append(path.stem + '.' + name)
            continue
        found.append(body)
        identities.append({'source':str(path), 'method':name, 'source_sha256':sha(path.read_bytes()),
                           'complete_body_sha256':sha(body.encode()), 'body_identical':True})
    return found
ss_path = root / 'tools/silksong-patches/src/mods/SilksongGameplayFeatures.cs'
ss_fields = transition_fields(ss_path.read_text(encoding='utf-8'))
identities.append({'source':str(ss_path), 'source_sha256':sha(ss_path.read_bytes()),
                   'declaration':'fast transition fields', 'complete_declaration_sha256':sha(ss_fields.encode()),
                   'body_identical':True})
parts.append('namespace ModsRuntimeNativeModel { public static partial class SilksongGameplayFeatures {\n' +
             '\n'.join([ss_fields] + bodies(ss_path, ('MaintainFastTransitions','RunRoomChange'))) + '\n} }')
for game, folder in (('HollowKnight','hollow-knight-patches'), ('Silksong','silksong-patches')):
    path = root / 'tools' / folder / 'src/mods' / (game + 'Cheats.cs')
    parts.append('namespace ModsRuntimeNativeModel { internal sealed class ' + game + 'SpeedCheat {\n' +
                 '        public void Select(float speed) => SetSpeed(speed);\n' +
                 '        public void Tick() => MaintainSpeed();\n' +
                 '\n'.join(bodies(path, ('SetSpeed','MaintainSpeed','RestoreSpeed'))) + '\n} }')
# UNLOCK ALL MAPS of both games, the action with its answer, and Silksong's AUTO MAP (#188).
def unlock_maps(game, folder):
    path = root / 'tools' / folder / 'src/mods' / (game + 'Cheats.cs')
    text = path.read_text(encoding='utf-8')
    start = text.index('                case "unlock_maps":\n                    ')
    action = text[start:text.index('                case ', start + 1)]
    # The global PlayerData is another test's stand-in.
    return ('internal static class ' + game + 'MapCheat {\n' +
            '        public static string Run(string id, PlayerData data) { switch (id) {\n' + action +
            '                default: return null; } }\n        static string Text(string value) => value;\n' +
            '\n'.join(bodies(path, ('UnlockMaps',))) + '\n}').replace('global::', '')
parts.append('namespace ModsRuntimeNativeModel { ' + unlock_maps('HollowKnight', 'hollow-knight-patches') + ' }')
parts.append('namespace ModsRuntimeNativeModel.SilksongMaps {\n' + unlock_maps('Silksong', 'silksong-patches') +
             '\ninternal static partial class SilksongAutoMap {\n' +
             '\n'.join(bodies(ss_path, ('MaintainAutoMap', 'RestoreMap', 'ClearMapOwnership', 'SetMapFlag', 'GetMapFlag',
                                        'SetMapFlagValue', 'BeforeAuthoritativeBoolSet'))) + '\n} }')
output.parent.mkdir(parents=True, exist_ok=True)
output.write_text('using System;\nusing System.Collections.Generic;\nusing System.Reflection;\nusing DualSouls.Mods;\nusing DualSouls.Mods.Silksong;\nusing DualSouls.Skins.Runtime;\n' + '\n'.join(parts), encoding='utf-8')
model = Path(__file__).with_name('ModsRuntimeNativeModel.cs')
output.with_suffix('.manifest.json').write_text(json.dumps({'source_root':str(root), 'output':str(output),
    'output_sha256':sha(output.read_bytes()), 'bodies':identities, 'missing_methods':missing_methods,
    'generator':{'path':str(Path(__file__).resolve()), 'sha256':sha(Path(__file__).read_bytes())},
    'boundary_model':{'path':str(model), 'sha256':sha(model.read_bytes()),
        'ss':['Unity component lifetime is synchronous managed invocation, not Unity scheduling',
              'CheatManager/PlayerData/native gameplay helpers are typed models',
              'Menu/skin library and JNI are no-op dependencies',
              'LineFileTweakStore is in-memory with explicit modeled flush failure',
              'Fast transition and game speed bodies unchanged; TimeManager models only its own scale and the limit of 1'],
        'hk':['Complete map and fast transition fields, MapRegionBaseline and listed map/restoration/transition bodies unchanged',
              'MapTick and TransitionTick are modeled entries; other feature teardown helpers are no-ops',
              'SetBool model uses its receiver, not exact native singleton semantics',
              'UpdateGameMap model covers Crossroads/Greenpath and modeled exception only'],
        'not_proven':['native/IL2CPP timing', 'Unity/GPU rendering', 'save serialization', 'live gameplay parity']},
    'envelope_changes':['remove UNITY_ANDROID guard', 'remap namespace to ModsRuntimeNativeModel',
                        'replace UnityEngine using with adapter namespace', 'remove outer using directives']}, indent=2))
