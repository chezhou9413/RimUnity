from compare import *
from xml.etree import ElementTree as ET
def messages(p):
 lines=(p/'Player.log').read_text(encoding='utf8',errors='replace')
 assert '[VulkanStartup]' in lines and '[FullVerify]' in lines and '!!!CRASH!!!' not in lines
 blocks=re.split(r'(?m)^(?=\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.)',lines)
 for b in blocks:
  m=re.match(r'\S+ \S+\s+(WARN|ERROR|CRIT|INFO) (.*)',b)
  if not m:continue
  level,s=m.groups()
  ex=any(re.search(r'\b\w*Exception\b',line) for line in b.splitlines() if not line.lstrip().startswith('at '))
  if level=='INFO' and not ex:continue
  ru=bool(re.search(r'RimUnity|FullVerify',b,re.I))
  s=re.sub(r'(?i)rimunity\.fullverify\.[0-9a-f]+\.(?:a|b|runner)\b','RimUnity.FullVerify.TEST',s)
  s=re.sub(r'0x[\da-fA-F]+','0xPTR',s)
  s=re.sub(r'\d+(?:[.,]\d+)?\s*ms\b','N ms',s)
  yield level,ru,ex,s
def audit(p):
 report=[];records=[];logs=[];ids=[]
 for r in ['A1','B1','A2']:
  dest=p/r
  assert (dest/'done').exists()
  data=load(dest/'identity.json')
  target=load(dest/'expected.json')
  assert data['IsStandalone'] and data['ResourceRoot'] and len(data['rows'])==3
  for t in data['rows']:
   f=('Round5/B' if r=='B1' else 'Round1-06aa/A')+'/'+t['Key']+'.dll'
   assert target[t['Key']]==t['sha']==hashlib.sha256((O.parent/f).read_bytes()).hexdigest().upper()
   ids.append(dict(run=r,**t,root=data['ResourceRoot'],provider=data['Provider'],version=data['Version']))
  actual=[k.lower() for k in data['mods']]
  req=[n.text.lower() for n in ET.parse(dest/'requested.xml').findall('activeMods/li')]
  assert not any(k in ('chezhou.rimunity','chezhou.rimunity_steam') for k in actual)
  assert 'fullverify' in actual[actual.index('ludeon.rimworld')-1]
  l=list(messages(dest));logs.append(collections.Counter(l))
  records.append(dict(run=r,actual=len(actual),requested=len(req),ordered=actual==req,extra=' '.join(set(actual)-set(req)),missing=' '.join(set(req)-set(actual)),
   error=sum(u in ['CRIT','ERROR'] for u,_,_,_ in l),warning=sum(u=='WARN' for u,_,_,_ in l),exception=sum(e for _,_,e,_ in l),
   ruError=sum(u in ['CRIT','ERROR'] and ru for u,ru,_,_ in l),ruWarn=sum(u=='WARN' and ru for u,ru,_,_ in l),ruException=sum(ru and e for _,ru,e,_ in l)))
 for k in sorted(set().union(*logs)):
  report.append(dict(level=k[0],ru=k[1],exception=k[2],message=k[3],A1=logs[0][k],B1=logs[1][k],A2=logs[2][k]))
 out=p/'Comparison';out.mkdir(exist_ok=True)
 writecsv(out/'identity.csv',ids);writecsv(out/'logs.csv',report);writecsv(out/'audit.csv',records)
 print(p.name,records)
 for t in report:
  if t['ru'] and t['B1']>t['A1']:print('REVIEW',t)
if __name__=='__main__':audit(O/sys.argv[1])
