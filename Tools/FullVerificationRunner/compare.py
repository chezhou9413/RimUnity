import numpy as np,json,sys,hashlib,math,re,csv,collections
from PIL import Image
from pathlib import Path
O=Path(__file__).resolve().parents[2]/'Artifacts/Verification-Full'
def load(p):return json.loads(p.read_text(encoding='utf-8-sig'))
def digest(d):return hashlib.sha256(json.dumps(d,ensure_ascii=False,sort_keys=True,separators=(',',':')).encode()).hexdigest()
def clean(d):
 if isinstance(d,list):return [clean(x) for x in d]
 if isinstance(d,dict):return {k:clean(x) for k,x in d.items()}
 if isinstance(d,str):return re.sub(r'Material#\d+','Material#',d)
 return d
def stats(d):
 entities=d['entities'];up=d['uploads'];draw=d['draws']
 kinds=['ParticleSystem','ParticleSystemRenderer','TrailRenderer','LineRenderer']
 return dict(instances='/'.join(str(sum(t['kind']==k for t in entities)) for k in kinds),
 active='/'.join(str(sum(t['kind']==k and t['active'] for t in entities)) for k in kinds),
 particles=sum(t['info'].get('particleCount',0) for t in entities),points=sum(t['info'].get('points',0) for t in entities),
 strip=sum(t['info'].get('positionCount',0) for t in entities if t['kind']=='TrailRenderer'),line=sum(t['info'].get('positionCount',0) for t in entities if t['kind']=='LineRenderer'),
 inputs=len(up),draws=len(draw),passes=sum(x['mat']['passCount'] for x in draw),vertices=sum(x['vertices'] for x in draw),indices=sum(x['indices'] for x in draw),sha=digest(d))
def read(p,k):return np.asarray(Image.open(p/'shots'/(k+'.png')).convert('RGB'))
def delta(a,b):
 d=np.abs(a.astype(np.int16)-b)
 mse=(d.astype(float)**2).mean()
 return dict(max=int(d.max()),mae=float(d.mean()),pct=float((d.max(axis=2)>1).mean()*100),psnr=float(10*math.log10(255**2/mse)) if mse else 'inf'),d
def writecsv(p,rows):
 with p.open('w',encoding='utf-8-sig',newline='') as out:
  w=csv.DictWriter(out,fieldnames=list(rows[0]));w.writeheader();w.writerows(rows)
def select_runs(root,options):
 if 'ab' in options and 'current' in options:
  raise ValueError('Choose ab or current, not both')
 if 'ab' in options:return ['A1','B1']
 if 'current' in options:return ['C1','C2']
 if any((root/r).is_dir() for r in ['C1','C2']):
  if any((root/r).is_dir() for r in ['A1','B1','A2']):
   raise ValueError('Mixed frozen and current runs: select ab or current')
  return ['C1','C2']
 return ['A1','B1','A2']

def frame_keys(root,runs):
 if len(set(runs))<2:raise ValueError('At least two distinct runs are required')
 captures={}
 expected=set()
 for r in runs:
  p=root/r
  if not (p/'done').is_file():raise ValueError(f'Incomplete run: {p}')
  captures[r]={f.stem for f in (p/'shots').glob('*.png')}
  expected.update(captures[r])
  expected.update(f.name.removesuffix('.meta.json') for f in p.glob('*.meta.json'))
  expected.update(f.stem for f in p.glob('*-o*.json') if f.stem.endswith(('-on','-off')))
 if not expected:raise ValueError(f'No frames in {root}')
 pages={'Lab':'Facing Atlas Motion Noise Space Physics Trail Strip Line Overflow','Aux':'Switch Blend Light'}
 if root.name in pages:
  expected.update(page+t+'-on' for page in pages[root.name].split() for t in ['015','060','150'])
 elif root.name in ('North','Frost','Auto'):
  expected.update(k+'-on' for k in ['Colony00','Colony12','Mod015','Mod060','Mod150'])
 for key in list(expected):
  if not key.endswith(('-on','-off')):raise ValueError(f'Unexpected frame name: {key}')
  expected.update(key.rsplit('-',1)[0]+suffix for suffix in ('-on','-off'))
 for r in runs:
  missing=expected-captures[r]
  if missing:raise ValueError(f'{root/r}: missing frames {sorted(missing)}')
  for key in expected:
   for suffix in ('.json','.meta.json'):
    if not (root/r/(key+suffix)).is_file():raise ValueError(f'{root/r}: missing {key+suffix}')
 return sorted(expected)

def join_draws(frame,key):
 # Match original per-process material names before comparison normalizes them.
 inputs=frame['uploads']
 joined=collections.defaultdict(set)
 start=0
 for j,draw in enumerate(frame['draws']):
  if start==len(inputs):break
  # Scene.Board has the same material name and layer as some first-cell draws.
  if (draw['vertices']==4 and draw['indices']==6 and draw['bounds']['size']==[58,0,36]
      and draw['bounds']['center']==[0,0,0]):continue
  remaining=draw['indices']
  end=start
  while remaining>0 and end<len(inputs):
   item=inputs[end]
   if (item['mat']!=draw['mat'] or item['layer']!=draw['layer']
       or not 0<item['indices']<=remaining):break
   remaining-=item['indices']
   end+=1
  # Unrelated map draws must never partially consume an upload range.
  if remaining!=0:continue
  for i in range(start,end):joined[inputs[i]['cell']].add(j)
  start=end
 if start!=len(inputs):raise ValueError(f'{key}: unmatched upload {start} of {len(inputs)}')
 return joined

def examine(root,runs):
 keys=frame_keys(root,runs)
 out=root/'Comparison';out.mkdir(exist_ok=True)
 scenes=[];metrics=[];cells=[];audit={}
 for key in keys:
  maps=[];imgs=[]
  for r in runs:
   p=root/r
   raw=load(p/(key+'.json'))
   joined=join_draws(raw,f'{p}/{key}')
   d=clean(raw)
   im=read(p,key)
   if im.shape!=(720,1280,3):raise ValueError(f'{p}/{key}: invalid image size')
   if d['mask']!=(-1 if key.endswith('-on') else 0):
    print('MASK FAIL',r,key,d['mask'])
    if 'pilot' not in sys.argv:raise ValueError('invalid bloom state')
   imgs.append(im);maps.append(d)
   meta=load(p/(key+'.meta.json'))
   # Avoid the grid/labels for blank frame detection.
   roi=np.stack([im[240*(i//4)+35:240*(i//4)+225,320*(i%4)+15:320*(i%4)+305] for i in range(12)])
   scenes.append(dict(key=key,run=r,tick=meta['tick'],peak=int(roi.max()),var=float(roi.std()),**stats(d)))
   if roi.max()-roi.min()<20:raise ValueError(f'{p}/{key}: blank frame')
   for i in range(13):
    e=[x for x in d['entities'] if x['cell']==i];u=[x for x in d['uploads'] if x['cell']==i]
    ev={k:v for k,v in d['events'].items() if k.startswith(str(i)+'-')}
    cells.append(dict(key=key,run=r,cell=i,active=sum(x['active'] for x in e),particles=sum(x['info'].get('particleCount',0) for x in e),
     points=sum(x['info'].get('points',0)+x['info'].get('positionCount',0) for x in e),
     events=json.dumps(ev,ensure_ascii=False),inputs=len(u),commands=len(joined[i]),commandIDs=' '.join(map(str,sorted(joined[i]))),vertices=sum(x['n'] for x in u),indices=sum(x['indices'] for x in u),
     state=digest(e),geometry=digest(u),layout=' '.join(t.split(':')[1] for t in meta['layouts'] if t.startswith(str(i)+':'))))
  for i,r in enumerate(runs[1:],1):
   x,y=maps[0],maps[i]
   diff=[k for k in x if x[k]!=y[k]]
   dd,d=delta(imgs[0],imgs[i])
   pair=runs[0]+'-'+r
   metrics.append(dict(key=key,compare=pair,diff=' '.join(diff),**dd))
   if diff or dd['max']: print(key,r,diff,dd['max'],round(dd['mae'],6),round(dd['pct'],4))
   if diff:
    audit[key+'-'+r]={}
    for k in diff:
     a,b=x[k],y[k]
     audit[key+'-'+r][k]=dict(lens=[len(a),len(b)],edits=[(j,v,w) for j,(v,w) in enumerate(zip(a,b)) if v!=w][:3]) if isinstance(a,list) else [a,b]
   if 'quick' not in sys.argv:
    heat=np.minimum(d.max(axis=2)*12,255).astype(np.uint8)
    Image.fromarray(np.stack([heat,heat//4,heat//12],axis=-1)).save(out/(key+'-'+pair+'-heat.png'))
    Image.fromarray(np.concatenate([imgs[0],imgs[i]],axis=1)).save(out/(key+'-'+pair+'-pair.png'))
 if metrics:
  for f,rows in [('scenes',scenes),('metrics',metrics),('cells',cells)]:writecsv(out/(f+'.csv'),rows)
  (out/'discrepancies.json').write_text(json.dumps(audit,ensure_ascii=False,indent=1),encoding='utf8')
  print(root,len(scenes),'frames',len(audit),'structure mismatches')
if __name__=='__main__':
 root=O/sys.argv[1]
 examine(root,select_runs(root,sys.argv[2:]))
