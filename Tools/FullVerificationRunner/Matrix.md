## 特性、格号和边界

此表的负例只对应冻结版本 A/B。验证当前工作区的闭环及五种纹理模式时，在仓库根目录执行
`& Tools/FullVerificationRunner/Run.ps1 -Name NativeLinesNew -Cases Lab -Runs C1,C2`，每次使用新的 Name。
C1/C2 直接从 1.7/Assemblies 暂存并校验当前运行时，保留原始点列和 loop 标志，不捕获或改写 Line 的输入。
02、05、08 为闭环，05 额外启用圆角，11 为两点退化闭环。04、09 保留 12 个点并逐段重复纹理。

每页从左至右、从上至下编号 01–12。每个时间点同一状态成对采 Bloom。下表“通过”指三次运行对该项的逻辑状态、提交和画面一致，负例单列。原始逐格数据在各组 Comparison/cells.csv 和 cells-compare.csv，按页面、步号、开关、格号定位。格号对照源文件为 Cases.cs、Dynamics.cs、Extra.cs。

|页与格|输入及断言|结果|
|---|---|---|
|Facing 01–05|View、World、Local、Facing、Velocity。法线方向 0.6、flip、pivot、03 非均匀局部缩放、04 三维旋转|通过|
|Facing 06–09|拉伸速度与长度因子、零速度退化及负缩放、水平与垂直面片|通过|
|Facing 10–12|四面体单槽、双槽，均匀与非均匀法线、切线、XYZ 尺寸、负缩放、初始和寿命内 3D 旋转|通过|
|所有主粒子页 01–05|依序 None、Distance、OldestInFront、YoungestInFront、Depth，之后按五格重复。包括投影、零旋转、透明顺序|通过|
|Atlas 01–03、04–06|2×2 Grid 与四纹理 Sprites，各测 Lifetime、Speed、FPS，UV2 和 AnimBlend、跨纹理分段|通过|
|Atlas 07–12|Custom1/2 XYZW、StableRandomXYZW、VaryingRandomXYZ、SizeX/XYZ、Rotation/3D、Center、Velocity、UV2–4、重复 VertexID、AgePercent、AnimFrame、Speed。12 浮点容量分组测试|通过|
|Atlas 07–12、Facing|常色、单与双渐变、线性和 Gamma 渐变、按速度颜色、半透明与 HDR 加法材质，Bloom 两态|通过|
|Motion 01–12|Circle、SingleSidedEdge、CircleEdge 循环，Loop/PingPong、270°、非恒定积分。线性、轨道、径向、速度修正、限速、力、单轴/三轴寿命与速度尺寸旋转|通过|
|Motion 07–12、Space 01–12|WindZone、球形力场、Initial/Current 继承，移动发射器|通过|
|Noise 01–09、10–12|每行依次 Low/Medium/High，前三组三格分别为 1/2/3 倍频，独立三轴增补，位置、旋转、尺寸同时加权|通过|
|Space 01–09|Local、World、Custom 各三格，分别取 Hierarchy、Local、Shape。自定义坐标系平移、旋转、非均匀缩放|通过|
|Space 01–04|四个实际离屏相机小目标，空剔除掩码，深度 4、NaN、-1、-1。实录 rt1、rt2、rt3、rt0，同深度稳定|通过|
|Physics 01–04、05–08、09–12|每四格依次为回调、进入时 Kill、球碰撞、自由运动。查询 Disabled、One、All。后两组分别触发 Trigger、Birth、Collision、Death 子发射，颜色/尺寸/旋转继承及子系统速度继承模块|通过|
|Trail 01–05、06–10|依次 Stretch、Tile、DistributePerSegment、RepeatPerSegment、Static。前五局部随粒子死亡，后五世界独立续存。交叉宽度/寿命受尺寸控制、继承颜色、常量与渐变、常量与曲线宽度，06–08 复杂流|通过|
|Trail 11–12|Ribbon，1 与 2 条，连接次序、几何和着色|通过|
|Strip 01–12|五纹理模式循环，交替 Unlit/Lit 通道及 View/TransformZ，圆角、端帽、宽度曲线和渐变。第 2 步同龄前缀 24 点，第 37 步停发，第 99 步重发，12 持续停发并自动销毁|通过|
|Line 01–05、06–12|世界及带旋转平移非均匀缩放父级的局部线，交替光照数据、对齐、圆角、端帽、开放线与首尾重复点，含 2/12/128 点|通过|
|Line 02、05、08、11|原生 loop=true 在 A/B 均抛 NotSupportedException，捕获后改用显式重复首点展示|负例一致，原生闭环不支持|
|Line 03、05、08、10|DistributePerSegment 与 Static 在 A/B 均拒绝，捕获后展示 Stretch|负例一致，不支持|
|Line 04、09|RepeatPerSegment 多段拒绝，单段提交成功，其余格含 Tile/Stretch|负例及单段通过|
|Overflow 01–06|简单/复杂网格、24,000 顶点多个输入及单个 66,000 顶点越界独立提交，04 中期关闭再启用|通过|
|Overflow 07–12|两组 84 粒子长轨迹，各 50,400 拖尾顶点，跨共享页，Zero、Default 与简单流|通过|
|Switch 01–12|复杂网格首输入开关控制同一批渲染器落在不同页布局。02 简单网格、03 简单拖尾、04–09 复杂四角流、10–12 图集|通过|
|Blend 01–12|StandardParticle 颜色模式 0–5，颜色乘、加、叠加、颜色、减、差的参数组合，翻页插值和多种宿主混合管线|通过|
|Light 01–12|隔离测试 Shader 读取真实法线计算方向光，面片、非均匀网格与拖尾|通过|

**接口边界。** 两个版本均无 cameraScale、SortingGroup、独立 InheritVelocity 子发射器枚举或第五类 Kill 回调。速度继承走子系统 InheritVelocity 模块，Kill 是事件处理动作，另有 Inside、Outside、Enter、Exit 四类回调。Size 对应实际 SizeX/SizeXY/SizeXYZ 系列，本次测 SizeX 与 SizeXYZ。单个输入超过 65,536 顶点时走独立网格，多个输入累计过限才触发共享页切分。未把不支持的能力记作正常显示通过。
