from compare import *
from datetime import datetime
T=Path(__file__).resolve().parent
roots=[O/q for q in sys.argv[1:]]
def table(header,values):
 return '\n'.join(['|'+'|'.join(header.split())+'|','|'+'---|'*len(header.split())]+['|'+'|'.join(map(str,row))+'|'for row in values])+'\n'
def rows(p,name):return list(csv.DictReader((p/'Comparison'/name).open(encoding='utf-8-sig')))
def num(x):
 f=float(x)
 return '∞' if math.isinf(f) else '0' if f==0 else f'{f:.6g}'
def render(x):return ' / '.join(num(x[k]) for k in ['max','mae','pct','psnr'])
def frozen_hashes(base):
 return {label:{name:hashlib.sha256((base/sub/(name+'.dll')).read_bytes()).hexdigest().upper()
                for name in ('RimUnity.Core','RimUnity','RimUnity.Spine')}
         for label,sub in [('A','Round1-06aa/A'),('B','Round5/B')]}
def paths(p,k):
 f=[p/f'{x}/shots/{k}.png' for x in ['A1','B1','A2']]
 f.extend(p/f'Comparison/{k}-A1-{run}-{suffix}.png' for run in ['B1','A2'] for suffix in ['pair','heat'])
 assert all(x.is_file() for x in f)
 return f
def review(p,k):
 return '### '+p.name+' · '+k+'\n\n'+'\n'.join('- '+name+' '+chr(96)+str(path)+chr(96) for name,path in zip(['A1','B1','A2','AB 并排','AB 热图','AA 并排','AA 热图'],paths(p,k)))+'\n'
def bykey(p):
 return sorted({r['key'] for r in rows(p,'metrics.csv')})
def auditrows(p):
 for x in rows(p,'audit.csv'):
  yield [str(p.relative_to(O)),x['run'],x['actual']+'/'+x['requested'],x['ordered'],x['error'],x['warning'],x['exception'],x['ruError'],x['ruWarn'],x['ruException']]
def totals(p):
 out=[]
 metrics={(m['key'],m['compare']):m for m in rows(p,'metrics.csv')}
 for x in rows(p,'scenes.csv'):
  if x['run']!='A1':continue
  k=x['key'];ab=metrics[k,'A1-B1'];aa=metrics[k,'A1-A2']
  out.append([k,x['active'],x['particles'],x['points'],x['strip']+'/'+x['line'],x['inputs'],x['draws']+'/'+x['passes'],x['vertices']+'/'+x['indices'],x['sha'][:10],(ab['diff'] or '=')+'/'+(aa['diff'] or '='),render(ab),render(aa)])
 return table('样本 活跃四类 粒子 拖尾点 Strip/Line点 输入 绘制/Pass 顶点/索引 A摘要 AB/AA结构 AB像素 AA像素',out)
def identity(p,frozen):
 for r in ['A1','B1','A2']:
  v=load(p/r/'identity.json')
  actual={t['Key']:t['sha'] for t in v['rows']}
  if (not v['IsStandalone'] or not v['ResourceRoot'] or len(v['rows'])!=3
      or actual!=frozen[r[0]] or actual!=load(p/r/'expected.json')):
   raise ValueError(f'{p/r}: loaded assemblies differ from frozen {r[0]}')
  yield [str(p.relative_to(O)),r,v['IsStandalone'],v['Version']+' / '+v['Provider'],v['ResourceRoot'],','.join(sorted(t['sha'][:10] for t in v['rows']))]
def bl(p):
 for key in bykey(p):
  if key.endswith('-on'):
   a,b=read(p/'A1',key),read(p/'A1',key[:-2]+'off')
   yield [str(p.relative_to(O)),key,render(delta(a,b)[0])]
def make(output=O):
 if not roots:raise ValueError('Specify the historical A1/B1/A2 groups to report')
 for p in roots:
  keys=frame_keys(p,['A1','B1','A2'])
  actual=collections.Counter((r['key'],r['compare']) for r in rows(p,'metrics.csv'))
  if actual!=collections.Counter((k,pair) for k in keys for pair in ('A1-B1','A1-A2')):
   raise ValueError(f'{p}: incomplete comparison metrics')
 summary=(O/'Verdict.md').read_text(encoding='utf-8-sig')
 sections=[summary,'## 证据口径及复现']
 sections.append("""- 游戏本体为 1.7.5028 rev893，直接启动 RimWorld.exe，独立 -savedatafolder。1280×720 窗口，关闭边缘滚动与声音。使用 UnityEngine.ScreenCapture.CaptureScreenshot 读取 Waylith Vulkan 渲染完的最终彩色帧，未用离屏图替代最终截图。UIRoot_Play 的界面隐藏，展示页另绘格线及编号。所有正式原图按尺寸、去边框及标签后的像素范围逐张筛查，另抽查缩略图。差图为纯黑代表相同，不能用来判断原图是否空白。
- 两个冻结目录只读，Tools/Copy-RuntimePackage.ps1 复制到 pkgA、pkgB。每次只暂存一版，在 Harmony 之后、Core 之前加载唯一临时 ID，Runner 最后。原始 ModsConfig 的 knownExpansions 完整复制，按存档头重建 activeMods，以 Autostart.rws 副本自动进图。仅在独立测试进程安装 Harmony 采样和受控时钟，进程退出后全部消失。所有运行都在 finally 删除本次创建的模组，保留隔离目录以复核。
- 通用核对脚本在 Tools/FullVerificationRunner。Run.ps1 的 Name 必须换成新目录名。Study/Lab 使用早期 Runner，Fixed 使用同一场景并强制保持 Bloom 32 位掩码及重置模拟时钟，Locked 另外启用 -LockUniforms。各版本的测试 DLL 保留在相应目录的 Runner.dll。Locked 只复用同组同版隔离测试的纹理、Shader 及 Bundle 缓存。每个目录下 Player.log、identity.json、expected.json、requested.xml 和按样本命名的 JSON 是原始依据。Control/Frost 在 -LockUniforms 之外加 -Control，重测输入顺序和无粒子背景。
- 在仓库根用 PowerShell 执行 & Tools/FullVerificationRunner/Run.ps1 -Name NewLab -Cases 'Lab','Aux' 和 & Tools/FullVerificationRunner/Run.ps1 -Name NewCloud -Cases 'North','Frost' -LockUniforms。统计命令为 python -X utf8 Tools/FullVerificationRunner/compare.py <组/场景>，audit.py、coverage.py 参数相同。inventory.py 的 mods 核实云记录，before 和 after 比较 SHA-256。新的复现应使用独立证据根，避免覆盖本次清单。
- 主样本以实际游戏 CameraDriver 对准首位殖民者，暂停后再推动恰好 12 游戏 Tick。展示页固定 67° 斜视机位及正交半高 14，以 1/60 秒推进 15、60、150 步，分别约 0.25、1、2.5 秒。BridgeTime 仅展示时按此步长运行，取图停表。暂停地图绘制仅限展示阶段。生成的板面和编号用于隔离背景，不遮盖殖民地画面。
- entities 记录注册对象中的四类组件、是否有效、层、材质、Shader 名和键、队列、Pass、模式、存活计数与公开粒子数值的 SHA-256。注册对象包括休眠模板、Line 内部禁用的 TrailRenderer。粒子列对注册表求和，非纯活跃数。active 顺序为粒子系统 / 粒子渲染器 / TrailRenderer / LineRenderer。事件 sub0/1/2/3 为 StartSubEmission 入口次数。相机顺序见 cameras。
- uploads 记录进入批处理的输入、Bounds 和索引、顶点 SHA-256。先将分通道按与 packed 相同字段顺序重排再比较。meta.json 保留实际布局。draws 是 Graphics.DrawMesh 成功调用，按 Mesh 首次使用计顶点、按子网格计索引，含原生 CpuStorage 的完整缓冲字节哈希，每个材质的 Pass 数单列。地图原生 Verse 绘制不计入。展示页含背景板 1 次、4 顶点、6 索引及仍存在的其他场景绘制。cells.csv 用连续的索引段、材质和 Layer 核验合批后命令归属，同一命令可以覆盖多格，不要跨格相加。
- 结构比较仅归一化 Material#数字 这类进程内默认名。运行身份、Tick、布局、时间另存。未对浮点数、粒子轨迹、顶点、索引、Bounds 或着色状态取近似。表中摘要给出规范化完整 JSON SHA-256 前 10 位，全长见 Comparison/scenes.csv。Comparison/discrepancies.json 留存前几条不等记录与长度。对照按 RGB 8 位比较，不计截图 alpha。每组指标依次为最大绝对差、全 RGB 平均绝对差、任一通道差大于 1 的像素百分比、PSNR(dB)。热图为各像素最大通道差乘 12 后截断并映射到暖色。""")
 sections.append('## 程序集与存档')
 frozen=frozen_hashes(O.parent)
 hashes=[[label,name+'.dll',h] for label,files in frozen.items() for name,h in files.items()]
 sections.append(table('版本 文件 SHA-256',hashes))
 sections.append('每次进图后以实际程序集 Location 重新读盘计算 SHA-256，要求每名只有一个已加载程序集且 IsStandalone 为真。表中为每次 ResourceRoot，实际三份 DLL 路径在其 Assemblies 子目录下，逐个完整路径见各 Comparison/identity.csv。')
 sections.append(table('场景 运行 独立 版本与提供者 ResourceRoot 三哈希前缀',sum([list(identity(p,frozen))for p in roots],[])))
 cloud=[]
 for label in ['North','Frost']:
  m=load(O/(label+'.json'))
  cloud.append([label,Path(m['source']).name,m['version'],m['sha'],len(m['mods']),', '.join(x for x in m['mods'] if not m['installed'][x])or '无'])
 sections.append(table('样本 文件 版本 云与本地相同SHA1 原模组数 本机缺项',cloud))
 sections.append('两份 remotecache.vdf 条目均为 syncstate=1。源路径、SHA-256、完整头部 ID 顺序与磁盘映射分别见 North.json 和 Frost.json。')
 sections.append('## 日志及配置审计')
 sections.append(table('场景 运行 实载/请求 顺序相同 错误 警告 异常块 RU错误 RU警告 RU异常',sum([list(auditrows(p))for p in roots],[])))
 sections.append('按带时间戳的记录块计，错误含 ERROR/CRIT，异常检索 Exception 并排除堆栈参数名，可与错误重叠。RU 标记含 RimUnity / FullVerify 字样的整块，包含提到 Runner 的第三方警告。按模板的 A1/B1/A2 次数见 Comparison/logs.csv。比较时归一化临时 GUID、指针与毫秒耗时。')
 sections.append('## 特效数据与像素对照')
 sections.append('AB 为 A1 对 B1，AA 为 A1 对 A2。等号代表结构完全相同。下表计数为 A1，出现差异的三轮并列计数另列。每组 CSV 同时保留全量原始精度。')
 for p in roots:
  sections.append('### '+str(p.relative_to(O))+'\n\n'+totals(p))
  scenes=rows(p,'scenes.csv')
  changed=[r for r in rows(p,'metrics.csv')if r['diff']]
  if changed:
   sections.append(table('样本 轮次 粒子 拖尾点 Strip点 Line点 输入 绘制 顶点 索引 摘要',[[x[k] for k in ['key','run','particles','points','strip','line','inputs','draws','vertices','indices']]+[x['sha'][:10]] for x in scenes if x['key'] in {q['key'] for q in changed}]))
 sections.append('### 开关有效性\n\nA1 的 Bloom ON 对 OFF，差是受控开关与宿主画面变化的合计。\n\n'+table('场景 样本 ON/OFF像素',sum([list(bl(p))for p in roots],[])))
 sections.append((T/'Matrix.md').read_text(encoding='utf8').replace('AUX','通过'))
 sections.append('## Nivarian 生产预设\n\n使用真实已加载包经 PrefabLoader.Load 和 Instantiate 建立副本，按系统顺序固定 Seed，位置与根缩放用于排版。09、10 给定世界线端点，11、12 用固定轨道运动产生轨迹。\n\n'+table('格号 逻辑资源路径',[[i+1,s]for i,s in enumerate(load(T/'presets.json'))]))
 sections.append((O/'Notes.md').read_text(encoding='utf-8-sig'))
 sections.append('## 现场复查\n\n'+(O/'cleanup.txt').read_text(encoding='utf-8-sig'))
 sections.append('## Neon 人工复核清单\n\n以下列出每页重点时刻两种 Bloom 的绝对路径。全部时刻及 AA 路径见 Images.md。')
 allpaths=[]
 for p in roots:
  for k in bykey(p):
   allpaths.append(review(p,k))
   if k.startswith('Raw') or not (k.startswith('Colony') or '060' in k or 'Overflow150' in k or 'Strip150' in k):continue
   a,b,_,pair,heat,*rest=paths(p,k)
   sections.append('### '+str(p.relative_to(O))+' '+k+'\n\n'+'\n'.join('- '+tag+' '+chr(96)+str(file)+chr(96) for tag,file in zip(['A','B','Diff','并排'],[a,b,heat,pair])))
 (output/'Images.md').write_text('\n\n'.join(allpaths),encoding='utf8')
 (output/'Report.md').write_text('\n\n'.join(sections),encoding='utf8')
if __name__=='__main__':make()
