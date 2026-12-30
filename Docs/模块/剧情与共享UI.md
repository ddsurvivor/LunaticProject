# 剧情与共享 UI

PR3 市场的[购物教学](../策划配置/剧情指令手册.md#cmd-shop)由剧本指令传入本次交易模式。阅读器在教学期间暂停推进，InventoryPanel 使用库存副本并在结算前复核购入清单。教学期间 NotificationManager 暂停发出新通知，NotificationItem 暂停停留计时。经验值提示 LevelUpTipPanel 复用道具提示的 hud_battle_menu_bg 底图。

章节页使用[章节界面原图](../../Assets/A美术/最新UI包0518/CG界面/章节界面.png)，需保留其 GUID。章节视频准备最多等待 5 秒，播放超过片长加 5 秒或收到解码错误时跳过视频，继续标题与存档选择。

<a name="b146"></a>
Playing 入场、战斗切换及读档期间遮住地图，AVG 保留专用入场遮罩。无剧情时在初始化后交还地图。地图阅读器执行 `CGACTIVE(0)` 后，地图只作背景，透明遮挡层继续拦截点击。跨表 `NEXT` 沿用当前背景，重新显示 CG 时恢复底图。阅读器完全关闭并返回地图后才恢复节点、拖动和缩放。战斗对话沿用自己的暗底。

Playing 的 GAMEOVER 使用[失败面板](../../Assets/Prefab/UI/失败.prefab)。GG1 是背景，GG3 供按钮反馈复用，两张图及其原 GUID 都需保留。

战斗对话沿用AVG阅读器，通过战斗适配管理暂停、真实时间与完成回调。避免把战斗专用预制体覆盖同步到通用AVG源模板。

B99[关卡流程测试设计](关卡流程测试.md)拟定通过正式推进入口、实际选择/检定及自然关闭回调验证剧情，分别覆盖正常阅读、自动/跳过、分支和中断；不直接触发`OnDialogueFinished`证明剧情可运行。该测试控制流程尚未实现，历史受控回归的范围不升级。

剧本编辑入口见 [剧本编辑器](../策划配置/剧本编辑器.docx)。阅读器和宿主的调用约定见 [剧本系统接口](剧本系统接口.md)。

<a name="b117"></a>
## B117 UI 切图对应关系

[设计稿与切图](../../Assets/A美术/ui-slices/README.md)以 1920×1080 为基准。14 张预览仅供对照。实有 57 个组件、22 个图标、9 张纹理。货币目录只有 `currency_a.png`，第二种货币保留原显示，待核实素材。

| 预览 | 对照入口 | 切图与动态内容 |
| --- | --- | --- |
| 01 主页 | StartScene / StartMenu / StartButton | title_logo_evernight、tile_grid_line、btn_home 三态。保留通关 CG 切换。继续旅程和读取存档均打开选档面板，退出英文用 EXIT GAME。 |
| 02 地图节点与时间栏 | 大地图System、任务节点 | [任务节点预制体](../../Assets/Prefab/大地图/任务节点.prefab)使用 map_node_normal、map_node_selected、panel_map_detail_bg 和 btn_map_confirm/cancel。索引 0、1 共享常态图，保留索引 2 和自定义图。同场景仅展开一个节点。移入新节点时立即停止旧动画并收起旧详情，节点停用时清除展开记录。刷新进度保留选中，取消恢复常态，确认沿用原剧情入口。左下角日期和时段预置在 `Playing/大地图Canvas/DownUI/timePanel`，复用 btn_home_pressed 切角底图，DaytimeSystem 更新文字，所有图文关闭射线检测。 |
| 03 对话框 | 剧本System、BattleDialogueView | [剧本阅读器新](../../Assets/Prefab/UI/剧本阅读器新.prefab)预置对话底框、姓名、滚动条及五个功能按钮，正文与分支实例化 [AVG正文](../../Assets/Prefab/剧本/AVG正文.prefab)。新旧预制体预置所需按钮、排版和 CanvasGroup，新版打字机也已预置。三个场景的“记录”入口见 09。 |
| 04 设置 | SettingPanel | [SettingPanel 预制体](../../Assets/Prefab/UI/SettingPanel.prefab)共用中型底框、三态分页按钮、开关和右侧轨道。语言与分辨率的遮罩及选项按钮全部预置，按数组顺序读写存档索引，分辨率顺序与 DataManager.resolutionPresets 一致。保留一个粒子特效开关。 |
| 05 存档 | SavePanel、SaveCell | [SavePanel](../../Assets/Prefab/UI/SavePanel.prefab) 内预置 [SaveCell](../../Assets/Prefab/UI/SaveCell.prefab)，首屏 6 行。与[发行存档配置](发行构建.md)一致，启用 01–10，停用旧的第 11 行。按 index 绑定进度，空槽隐藏载入。StartScene 的 loadOnly 开启，仅可读取。队伍面板保留保存与载入。 |
| 06 HUD | 战斗 UIManager | [战斗 HUD](战斗UI.md#b117-hud) 预置回合和队列、快进与设置、姓名板、角色与聚能、行动菜单、技能提示、状态详情和日志。 |
| 07 战斗指示 | [战斗UI](战斗UI.md) | 已用线条、圆盘和描边预制体替换，复用场景路径及仇恨线。完整关卡待验收。 |
| 08 教学 | TutorialUI | 战斗、Playing、AVG 共用 [TutorialPanel](../../Assets/Prefab/UI/TutorialPanel.prefab)。1448×822 中型弹窗预置插图、无图正文、翻页与完成按钮。截图按原比例显示，超过三页只显示数字页码。训练目标条实例化 [SpaceStationTrainingHint](../../Assets/Resources/UI/SpaceStationTrainingHint.prefab)，不拦截点击。 |
| 09 剧情记录 | 剧本System、记录面板 | Playing、AVG 与战斗阅读器共用 [StoryHistoryPanel](../../Assets/Resources/UI/StoryHistoryPanel.prefab) 与 [StoryHistoryRow](../../Assets/Resources/UI/StoryHistoryRow.prefab)。记录本轮生成的正文、前景字幕和已选分支，按剧本资源名分组，跳过未展示行。角色按姓名匹配行动条头像，缺图时显示文档图标。打开定位最新条目，暂停推进，返回保留原播放模式和选项。设置新剧本时清空，跨表跳转保留，不写存档。 |
| 10 随身物资 | 角色配置、物品格 | [TeamPanel](../../Assets/Prefab/UI/TeamPanel.prefab) 侧栏“物资”打开仓库。[SuppliesPanel](../../Assets/Resources/UI/SuppliesPanel.prefab) 复用 [SuppliesCell](../../Assets/Resources/UI/SuppliesCell.prefab)，每行五格，按消耗品、插件、材料分组，未分类道具保留在全部物资。合计显示占用格数和总件数，含已装配插件副本。普通道具仅查看说明，战斗快捷背包与交易页独立。战外选择插件后可切换队员，装配按钮显示目标姓名。已装配副本按持有人卸下，成功后刷新槽位和库存。顶部可切换属性加点与模因装配。 |
| 11 属性加点 | [AttributePanel](../../Assets/Resources/UI/AttributePanel.prefab)、[AttributeMember](../../Assets/Resources/UI/AttributeMember.prefab) | Playing 大地图可操作时按 Tab 直达角色配置的属性加点页，ESC 沿用主菜单入口。属性页切回随身物资时，空闲插件的装配目标跟随所选角色。物资页签实例化属性页和队员卡预制体。打开、重开和切换队员时逐人匹配参战棋子。战内主立绘按棋子形态加载，队员卡优先用该棋子的行动条头像，缺图则裁切同形态立绘。战外和未参战队员沿用剧情存档的 spriteName，显示过程不改写存档。五行按 Player 属性序号排列，预览含插件与临时加成。战内读取当前棋子实值，战外按队员槽和剧情形态读取基础配置。体能、意志每点分别增加 2 点生命、能量上限。作战和模式识别各取总值的一半向下取整，分别加到攻击和对抗。沟通、模式识别每点各加 2 个百分点暴击率。战内确认按差值刷新，不补满资源。减号和重置仅撤销本次增量，切换队员或离页清空草稿。确认时核对队员和剩余点数，写入当前存档对象，沿用原有存盘时机。 |
| 12 买入、13 售出 | MarketSystem、InventoryPanel、MarketItemCell | Playing、AVG 复用 [MarketPanel](../../Assets/Prefab/UI/Market/MarketPanel.prefab)，库存与清单只实例化 [ItemCell](../../Assets/Prefab/UI/Market/ItemCell.prefab)。悬停查看详情，左键加入，右键或点击清单减一。两页保留各自清单，确认时复查库存与玩家余额，按买入折扣价和售出原价合并结算，取消清空。商人编号取 shopId，商人库存与余额只在本次打开的副本中更新。沿用剧本折扣，不主动议价，商人余额不足时仍可收购物品。 |
| 14 模因装配 | MemeLoadoutPanel | [双槽面板](../../Assets/Resources/UI/MemeLoadoutPanel.prefab)复用队员卡，优先读取对应棋子的行动条头像及构图，缺图时按棋子形态取立绘。按目录编号实例化 [词条预制体](../../Assets/Resources/UI/MemeLoadoutRow.prefab)。战外从物资或属性页进入，可切换队员，换人及离页丢弃草稿。角色详情与战斗行动入口锁定原角色，沿用教学、权限和 2 AP 验证。 |

## 按钮音效

AudioManager 在事件系统处理前检查启用的 Selectable 列表，只为变化位置上的普通 Button 和 Toggle 补一次 ButtonSound，涵盖窗口重开、克隆与池化复用。移入使用 Hover，点击和提交使用 Click，Close、Back、Resume 等使用 Close，Confirm、ConfirmDeployment 与 Cancel 使用各自提示。Toggle 的代码赋值静音。CustomAdvancedButton 独立处理悬停、点击和长按，未填音效时使用默认值。

成功后才播放的按钮在绑定时调用 ButtonSound.UseBusinessClick，保留通用悬停。加减点用 AddPointButton，插件装卸用 Equip 和 Cancel。教程、侧栏和阅读器保留已有回调，旧表未配置 Collapse 时回退到 Close。地图节点展开只响一次。列表重绑只移除自身业务监听，避免移除公共音效。

新旧剧本阅读器的 Next 按钮由 ButtonSound 读取 Click，Inspector 不再绑定固定音频名。旧装备详情的 EasyButton 遇到 UIDetailPanel 装卸回调时，由 Player 在成功后发声。应用音效设置时，同步更新 AudioManager 音效池中已开始的音源，恢复音量不会重新触发按钮。

## 剧情跳过与音频清理

批量跳过先通过 `AudioManager.StopAll()` 停止全部音效并取消待加载音效；跳过过程中正文、选项提示及章节音效统一经 `PlayStorySound` 抑制，包括递归 NEXT 跳转。变量、奖励、分支与音乐指令继续执行；跳过在选项或控制行停止后，正常显示内容恢复音效。异常或提前离开都会释放跳过状态。

`StopAll()` 只取消音效请求，不取消BGM加载；音乐由 `停止音乐()` 独立取消。`播放音效(name,0)` 先取消该名称尚未完成的旧请求，已开始的循环播完当前一遍，尚未开始则改为单次，避免异步循环请求在结束指令之后重新启动。

返回主菜单仍经 `GM.LoadScene` → `TransitionRoutine` → `BeginSceneTransition`，同时停止音乐和音效并阻止转场期间播放。新场景加载后解除播放锁，但旧异步请求因版本过期不能恢复。B59的14项受控回归及主程序集编译通过，尚未替代真实AVG试听和Player验收，证据入口见[验收和结果](../验收和结果.md)。

阅读器关闭经 StopReaderAudio 清理音效并使旧音乐请求失效。剧情交给地图或战斗时保留常驻音乐源，目标场景按[场景配乐配置](../策划配置/剧情指令手册.md#guide-01-06)接管。普通隐藏、失败、销毁仍默认停乐。同一次关闭只执行一次清理，避免关闭动画结束后的禁用误停新页面音乐；重新显示或开始新剧本时恢复播放资格。关闭后的SOUND/MUSIC及推进不再执行播放。Game Over显式结束并隐藏剧情，移除延迟重播失败分支；无显式END的剧本在读到末尾后再次推进时同样结束并隐藏。临时隐藏仍不标记剧情完成。追加15项生命周期受控检查通过，真实试听待验收。

音效停止版本与音乐版本独立；加载成功后替换已播放循环时只清理活动音源，不取消同名后续请求。AudioManager销毁时先停止全部音源，再释放缓存句柄。手动推进入口允许末尾交给Next执行关闭，已关闭状态不消费后续输入。SOUND/MUSIC按指令名精确分发，音频名称及STOP参数去除首尾空白，STOP忽略大小写，非法循环参数不抛转换异常；MUSIC(name,1)继续兼容旧剧本。488条现有音频指令的格式和源音频引用检查通过；修正范围与验证边界见[本批结果](../验收和结果.md)。

## 共享视觉模块

加载页在 [单例预制体](../../Assets/Prefab/单例.prefab) 的 TransPanel → Canvas → GameObject → logo。修改 Image 的 Source Image，保持 Preserve Aspect 开启。当前图片为起源档案-中-横版。

### 交付位置

- `Assets/Art/UI/AvgCommon`：8 张独立 PNG，保留透明背景。复制自现有 AVG UI 素材，不改动原图及其导入配置。
- `Assets/Prefab/UI/AvgCommon`：Panel、Header、Button、Separator、Track、Portrait 六个通用 uGUI 组件。
- `Assets/Resources/UI/SpeedTimeline.prefab`：可直接编辑的完整速度条。
- `Artifacts/UI/SpeedTimelinePreview.png`：Unity 实际渲染的组件预览。

### 素材与九宫格

| 素材 | AVG 来源 | Border：左/下/右/上 |
|---|---|---|
| PanelCut | 返回开始菜单/切角面板 | 28/28/28/28 |
| HeaderCut | 返回开始菜单/标题栏 | 26/26/26/26 |
| ButtonNormal | 对话框/选项 | 40/12/28/12 |
| ButtonSelected | 对话框/选项选中 | 40/12/28/12 |
| Grid | 返回开始菜单/细网格 | 0，普通图像 |
| Accent | 返回开始菜单/标题强调 | 0，普通图像 |
| Close | 返回开始菜单/关闭/48×48 | 0，图标 |
| Scrollbar | 对话框/滚动条 | 0，普通图像 |

四种面板/按钮素材通过 Unity TextureImporter 设置九宫格；对应 Image 使用 Sliced。按 RectTransform 尺寸调整组件，避免直接缩放整个对象。按钮包含正常、高亮、按下和选中状态，业务点击事件留给使用者绑定。

### 速度条接入

`UIManager.speedTimelinePrefab` 可显式指定预制体；为空时自动加载 `Resources/UI/SpeedTimeline`。战斗开始后实例化到现有根 Canvas 顶部中央，不新增 Canvas 或 EventSystem。

`SpeedTimelineUI` 的 Track、Marker Template、Lane Offset 可在 Inspector 中调整。角色头像从右向左移动；青色/红色底线标识敌我，金色外框突出当前行动者。B82起仅头像根背景打开Raycast Target接收选中/聚焦，头像图像、裁切和装饰文字仍关闭射线；队列和当前行动者强调规则保留。

PortraitTemplate 默认隐藏，只作为实例模板，不会在实际战斗中多显示一个头像。预览图中的角色位置与头像是展示样例；实际战斗读取当前棋子、速度进度和角色头像配置。

### 重建与验证

重建与校验脚本已迁入本地临时目录 `tmp/Assets/Scripts/Editor/SpeedTimelinePrefabBuilder.cs`，不再随仓库提交，也不会默认加载到 Unity。需要重建时按临时测试方式加载并执行，完成后清理入口；测试报告存放在 `tmp/Results/`。

重建会覆盖专用输出目录中的 PNG 和预制体，并校验引用、切片、射线遮挡及组件预览；手动调整后的预制体请不要直接重建覆盖。

已完成 Unity 2021 批处理编译、导入、预制体引用与切片校验和离屏视觉检查；未在实际战斗 Play Mode 中完整运行。

## 战斗对话接入

### 战前剧情与战斗HUD（B80）

开场扫视/教程结束后进入`OpeningDialogue`阶段，触发本关`BattleStart`剧情；阅读器完全关闭后才显示开战演出并启动普通速度回合。空剧本、未配置对话管理器及抑制外部表现的自动测试立即经同一完成入口继续。随机种子初始化保留原先在剧情触发前的位置。重复关闭、取消/重开或旧场景回调不能重复开战或影响新场景。

`UIManager.OpeningDialogue`用CanvasGroup遮住战斗HUD，不关闭宿主Canvas、阅读器或业务组件。保存并恢复每个组的原透明度、交互/射线及启用状态，不强制激活原本关闭的面板；子组忽略父级时仍遮蔽。取消或UI停用释放遮罩，UI重启时按当前战前阶段重新接管。B80原实现按角色信息/行动/状态、头顶、速度条、聚能、战斗日志/通知及快进等手工引用遮罩，遗漏了若干Canvas直系节点。

B94将遮罩范围改为战斗Canvas的直系子界面，覆盖场景中的`BurstBar`、`Burst`、`burstPanel`及后续运行时创建的HUD，不再依赖手工面板清单。UIManager在Awake先遮罩，避免加载首帧先显示战斗界面；从部署/扫视/教程维持到开场阅读器完全关闭，扫视跳过和教程界面在战前阶段例外放行。进入剧情时立即重新遮罩，Canvas绘制前再次收纳当帧新增子节点；剧情阅读器、骰子和设置保持可见。无剧情时由原完成入口立即恢复快照，取消、重开及停用沿原清理路径。静态编译已通过，首帧闪现和完整关卡画面仍待Unity/Player实际验收。

剧情正文、骰子和设置继续使用原入口；开场剧情设置通过阅读器专用入口打开既有设置窗口，关闭设置不释放阅读器的暂停。战斗菜单热键在遮罩期间被阻止。部署界面不属于此遮罩，战中剧情沿用原显示行为。41项隔离Play Mode检查及双程序集编译通过，截图与夹具边界见结果页；真实剧本跳过、完整关卡及Player仍待用户验收。

### 正式实现

- `Assets/Prefab/Battle/BattleScene.prefab` 的旧阅读器已换为与AVG相同的 `Assets/Prefab/UI/剧本阅读器新.prefab` 嵌套实例，保留对话框、按钮、前景正文、CG、骰子及共享正文预制体的连接；复制AVG实际实例的布局覆盖。13个场景的实际 `BattleScene.UM.logSystem` 和适配引用均有效，因此没有重存任何场景。
- AVG场景、新版阅读器源资产、正文/选项源资产及其他既有预制体保持原文件内容。保留旧阅读器资产供其他引用使用，没有删除资源；没有改变剧本名、触发列表、关卡数值或Build Settings。
- 新增 `BattleDialogueView`，阅读器启用时独立持有战斗暂停，隐藏/禁用时仅释放自己的持有者；设置窗口的暂停不受影响。阅读器通过正常关闭入口完全隐藏后，一次通知本场对话管理器；禁用/卸载不继续旧场景回调。
- `UIManager.StartLog` 统一分发到对话管理器，再由内部显示入口打开阅读器并清空旧UI选中项。重复的完成通知不重复调用回调，管理器禁用清理旧回调；重复聚能就绪提示直接完成调用方，不阻塞后续。
- 战斗适配器启用阅读器的真实时间计时，覆盖逐字、自动/快进、背景/CG/震动与骰子，避免世界暂停使对话停止。AVG阅读器默认仍使用原时间方式，关闭淡出仍用其已有真实时间逻辑。
- 底部“设置”复用本场已有设置窗口。B117 第 09 页起，“记录”沿用共享阅读器的回看入口，不提供战斗存档。
