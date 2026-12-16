from compare import *
def matrix(p):
 out=p/'Comparison'
 cells=list(csv.DictReader((out/'cells.csv').open(encoding='utf-8-sig')))
 d={(c['run'],c['key'],int(c['cell'])):c for c in cells}
 rows=[]
 for key in sorted({c['key'] for c in cells}):
  pics=[read(p/r,key) for r in ['A1','B1','A2']]
  for i in range(1,13):
   a,b,c=(d[r,key,i] for r in ['A1','B1','A2'])
   y,x=divmod(i-1,4)
   tiles=[im[y*240:(y+1)*240,x*320:(x+1)*320] for im in pics]
   ab=delta(*tiles[:2])[0];aa=delta(tiles[0],tiles[2])[0]
   rows.append(dict(key=key,cell=i,geometry=a['geometry']==b['geometry']==c['geometry'],state=a['state']==b['state']==c['state'],
    events=a['events']==b['events']==c['events'],commands=a['commandIDs']==b['commandIDs']==c['commandIDs'],layoutA=a['layout'],layoutB=b['layout'],
    A1_B1=ab['max'],A1_A2=aa['max'],abPct=ab['pct'],aaPct=aa['pct'],abMean=ab['mae'],aaMean=aa['mae'],
    pixels=int((tiles[0][30:230,6:314].max(axis=2)>40).sum())))
 writecsv(out/'cells-compare.csv',rows)
 print(p.name,len(rows),'cell samples',sum(not(r['geometry'] and r['state'] and r['events'] and r['commands']) for r in rows),'mismatches')
if __name__=='__main__':matrix(O/sys.argv[1])
