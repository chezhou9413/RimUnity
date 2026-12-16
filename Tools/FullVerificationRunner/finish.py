from compare import *
before,after=load(O/'before.json'),load(O/'after.json')
assert before==after,'Inventory changed'
def filehash(f):
 with f.open('rb') as stream:return hashlib.sha256(stream.read()).hexdigest()
rows=[]
for k,v in before.items():
 rows.append('|'+k+'|'+str(len(v))+'|'+hashlib.sha256(json.dumps(v,sort_keys=True).encode()).hexdigest()+'|一致|')
msg=(O/'clean-state.txt').read_text(encoding='utf-8-sig')
(O/'cleanup.txt').write_text(msg+'\n\n|目录|文件数|排序后的路径及内容哈希映射 SHA-256|前后|\n|---|---|---|---|\n'+'\n'.join(rows)+'\n\n原始逐文件内容哈希为 before.json 与 after.json。测试用目录、日志及存档副本仅供本地复核，含私人游戏资料，请勿上传。正式组图像和日志哈希另见 evidence.csv。',encoding='utf8')
files=[]
for case in sys.argv[1:]:
 p=O/case
 for r in ['A1','B1','A2']:
  for f in list((p/r).glob('*.json'))+list((p/r/'shots').glob('*.png'))+[p/r/'Player.log',p/r/'requested.xml']:
   files.append(dict(file=str(f.relative_to(O)),sha256=filehash(f)))
 for f in (p/'Comparison').glob('*'):
  if f.is_file():files.append(dict(file=str(f.relative_to(O)),sha256=filehash(f)))
writecsv(O/'evidence.csv',files)
print('Indexed',len(files),'files')
