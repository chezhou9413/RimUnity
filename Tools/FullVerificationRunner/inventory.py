from pathlib import Path
import sys,hashlib,json,os,re,xml.etree.ElementTree as ET
base=Path(__file__).resolve().parents[2]
o=base/'Artifacts/Verification-Full'
u=Path(os.environ['USERPROFILE'])/'AppData/LocalLow/Ludeon Studios/RimWorld by Ludeon Studios'
steam=Path(os.environ['RIMWORLD_CLOUD_DIR'])
g=Path(os.environ['RIMWORLD_DIR'])
mods=g/'Mods'
o.mkdir(exist_ok=True,parents=True)
def hashfile(f,key='sha256'):
 with f.open('rb') as s: return hashlib.new(key,s.read()).hexdigest()
if sys.argv[1]=='mods':
 ids={}
 for root in [g/'Data',g.parents[1]/'workshop/content/294100',mods]:
  for a in root.glob('*/About/About.xml'):
   try: id=next(c.text for c in ET.parse(a).getroot() if c.tag.lower()=='packageid').strip().lower()
   except: continue
   ids.setdefault(id,[]).append(str(a.parents[1]))
 cloud=(steam/'remotecache.vdf').read_text(encoding='utf-8')
 for k in ['Frost','North','Auto']:
  n=os.environ.get('RIMWORLD_VERIFY_'+k.upper())
  if not n:continue
  if Path(n).name!=n:raise ValueError('Expected a save name without a directory')
  f=u/'Saves'/(n+'.rws')
  xml=ET.fromstring(f.read_bytes().split(b'</meta>')[0]+b'</meta></savegame>')
  meta=xml.find('meta')
  mod=[x.text.lower() for x in meta.find('modIds')]
  vdf=cloud.split('/'+n+'.rws"')[1].split('}')[0]
  sha=hashfile(f,'sha1')
  assert sha in vdf and re.search(r'"syncstate"\s+"1"',vdf)
  entries={i:ids.get(i.removesuffix('_steam'),[]) for i in mod}
  print(k,sha,len(mod),[i for i in mod if not entries[i]], [i for i in mod if 'nivarian' in i or 'rimunity' in i])
  (o/(k+'.json')).write_text(json.dumps(dict(source=str(f),sha=sha,sha256=hashfile(f),vdf=vdf,version=meta.findtext('gameVersion'),mods=mod,installed=entries),ensure_ascii=False,indent=1),encoding='utf8')
else:
 d={}
 for root in [u/'Saves',u/'Config',steam,mods/'RimUnity',mods/'Nivarian',base/'1.7/Assemblies']:
  assert root.is_dir(),root
  files={str(f.relative_to(root)):hashfile(f) for f in sorted(root.rglob('*')) if f.is_file()}
  d[str(root)]=files
  print(root,len(files),hashlib.sha256(json.dumps(files,sort_keys=True).encode()).hexdigest(),flush=True)
 (o/(sys.argv[1]+'.json')).write_text(json.dumps(d,indent=1))
 if sys.argv[1]!='before':
  a=json.loads((o/'before.json').read_text())
  for k in d:
   for f in set(a[k])|set(d[k]):
    if a[k].get(f)!=d[k].get(f):print('CHANGED',k,f)
