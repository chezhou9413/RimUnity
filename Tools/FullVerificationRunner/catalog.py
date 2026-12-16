from pathlib import Path
import gzip,json,os,re
p=Path(os.environ['RIMWORLD_DIR'])/'Mods/Nivarian/1.7/Data/RimUnity'
a=json.loads((p/'catalog.json').read_text(encoding='utf-8-sig'))['assets']
assets={}
for x in a:
 if x['type']!='Prefab':continue
 d=(p/x['file']).read_bytes()
 s=(gzip.decompress(d) if d.startswith(b'\x1f\x8b') else d).decode()
 assets[x['name']]=(s,x)
 if 'ParticleSystem' in s or 'LineRenderer' in s or 'TrailRenderer' in s: print(x['name'],s.count('ParticleSystem'),s.count('LineRenderer'),s.count('TrailRenderer'))
for n,(s,x) in assets.items():
 feats=set()
 for node in json.loads(s)['nodes']:
  for c in node['components']:
   for m in c.get('members',[]):
    if m['name'] in ('subEmitters','trails','textureSheetAnimation'):
     q={f['name']:f['value'].get('number') for f in m['value'].get('fields',[])}
     if q.get('enabled'):feats.add(m['name']+str(q.get('mode')))
    if m['name']=='renderMode' and m['value'].get('number')==4:feats.add('Mesh')
 if feats:print('features',n,feats)
names='particle_crystal_lamp_04 particle_coldfireParticle particle_plantGrowing particle_birthdayribbon particle_breedingLamp particle_orbital_fireworks particle_bloom particle_continium_destroy line_psyBeam line_continium_connection trail_rainbow_star trail_eyeRed'.split()
Path(__file__).with_name('presets.json').write_text(json.dumps([assets[n][1]['path'] for n in names],indent=2))
