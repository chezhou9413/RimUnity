from compare import *
def focus(p,runs):
 out=p/'Comparison';out.mkdir(exist_ok=True)
 rows=[];changes=[];clock=[]
 for f in sorted((p/'A1').glob('*-*.meta.json')):
  key=f.name.split('.')[0]
  views=[]
  for run in runs:
   d=clean(load(p/run/(key+'.json')))
   meta=load(p/run/f.name)
   ismod=key.startswith(('Mod','Raw'))
   ent=[q for q in d['entities'] if q['active'] and (not ismod or q['cell']>0)]
   up=[q for q in d['uploads'] if not ismod or q['cell']>0]
   ev={k:v for k,v in d['events'].items() if not ismod or not k.startswith('0-')}
   x=dict(entities=ent,uploads=up,events=ev)
   views.append(x)
   s=stats(dict(**x,draws=[]))
   rows.append(dict(key=key,run=run,active=s['active'],p=s['particles'],points=s['points'],strip=s['strip'],line=s['line'],inputs=len(up),verts=sum(z['n']for z in up),indices=sum(z['indices']for z in up),state=digest(ent),geometry=digest(up),events=digest(ev)))
   if 'bindings' in meta:
    bound=meta['bindings']
    unique=set((t['shader'],t['t'],t['global']) for t in bound)
    for sh,t,g in sorted(unique):clock.append(dict(key=key,run=run,shader=sh,sim=meta['clock'],bound=t,globalTime=g))
  for r,y in zip(runs[1:],views[1:]):
   x=views[0]
   if x==y:continue
   diff=[k for k in x if x[k]!=y[k]]
   ents=[(u['name'],v['name'])for u,v in zip(x['entities'],y['entities'])if u!=v]
   geom=[(u['mat']['name'],v['mat']['name'])for u,v in zip(x['uploads'],y['uploads'])if u!=v]
   changes.append(dict(key=key,run=r,diff=diff,entities=ents,uploads=geom))
   if key.endswith('-on'):print(key,r,diff,len(ents),ents[:2],len(geom),geom[:2])
 writecsv(out/'focus.csv',rows)
 if clock:writecsv(out/'uniforms.csv',clock)
 (out/'focus-diff.json').write_text(json.dumps(changes,ensure_ascii=False,indent=1),encoding='utf8')
 print(p,'differences',len(changes))
if __name__=='__main__':focus(O/sys.argv[1],['A1','B1'] if 'ab' in sys.argv else ['A1','B1','A2'])
