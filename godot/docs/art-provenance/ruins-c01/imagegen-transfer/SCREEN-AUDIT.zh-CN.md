# Empire 全画面素材来源审计

基线：正式 Godot 分支 fc42bd82c7735d41ce19ec75227400001d274a19。本清查从 C01 启动到结算；其他关只看实际资源绑定和共用入口. 生图有据≠商业使用合规；现存 PNG、有 SHA、或文件名写着“原创”≠确认为生图。将像素内容来源、视觉呈现和游戏规则分开。

| 画面 | 可追溯到 | 核查结论 |
| --- | --- | --- |
| 主菜单、读档 | grayflag-staging.json → menuArt；CampaignMenuScreen、CampaignShell、CampaignUiStyle | 主图绑定 runtime-hd/narrative-static/ch01-s05.png，能确认源文件但生成母图待核。部分底板、饰边、进度背景由代码定色造型。 |
| 序章、军令、点名、战后剧情 | StoryScreen、NarrativeProjection、grayflag-staging；camp-awakens.png、ferry-oath.png、ferry_dusk.gdshader | 两幅 C01 基础剧情背景有项目 ImageGen 原图记录，其他叙事插画不由这两图推断。暗化灯位和昼夜过渡为引擎调制。 |
| 部署、流程地图、过场、战果结算 | CampaignStagingScreen、CampaignNavigation、BattleResultScreen、CampaignUiStyle.FieldFrame、DispatchPanel | 贴图/头像/剧情图复用；dispatch-board-v1.png 的九宫切片不是程序作画；母图待核。底板/标签/部件若由 StyleBox 画装饰，记为代码外观；状态文字、按钮、回合进度是显示规则。 |
| 角色棋子和动画 | ruins-c01-actors.json、AssetCatalog、selected-assets.json；来源档 godot/docs/art-provenance/ruins-c01/README.md | Torren、Roderick、Elin 的命名精灵图和源图 SHA 已记；两张旧 commander 图的生图来源明确仍待核；其他旧兵种逐文件归档未齐。图表帧裁切和沿格运动不是作画。 |
| 大立绘、小头像 | PortraitCatalogResources、TacticalHudArt、TacticalHudPresentation、ruins-c01/portrait-*.png | 都有纹理入口，部分从实际待机帧裁出；旧立绘未逐个匹配生成母图，不能把兵种表的生成证据算成立绘证据。 |
| 远景、镜头、冷暖 | scenes/c01-01.json、backdrop.png、stage_lens.gdshader、BoardSceneRendering、BoardProjection | 远景是真 PNG，母图待核；相机、像素采样、地面投影和镜头晕影不是同一项。不可用全屏滤镜仿造素材。 |
| 地表、旧路、高差、树影 | ruins-c01-ground.json、PixelGroundView.PixelField、ProjectedGround、ValleyLight | 草、林、泥、石四个底材有生图文档。地貌网格、岸/石丘、摆放和基础光照为引擎；部分地表车辙、草岸掩膜和风化形状由代码产生，不能当生成过的纹理。 |
| 四座桥 | ruins-c01-ground.json → horizontalBridges[2]；twin-cartway.svg、twin-cartway-front.svg | 旧桥身、桥板、近栏均同两张代码造型 SVG。真实孔洞、上板行走、下层水的连续性是共享几何，不因改材料而割裂。 |
| 七组台阶 | PixelGroundView.AddStairs、BoardProjection.SetStairTreads | 原阶面贴生图石材，但亮暗和轮廓以程序组织；逻辑高度和实际拾取保留。可将阶面与挡板纹理分开换，不再靠颜色条伪装素材。 |
| 河、瀑布、岸脚与水花 | river_surface.gdshader、PixelGroundView.AddWaterfalls、water.png、waterfall.png、stone-lip-* / stone-foot-rubble.png | 旧河与瀑布图片可定位，母图待核；崖唇与部分岸石有证据。水位流向和倒影是引擎；波峰、碎光、水花的装饰形状有数学实时生成，需用生图纹理承载。 |
| 石关、营帐、据点、树石小景 | scenes/c01-01.json → placements、environment-catalog、PixelGroundView.Sites | 开放拱门、岗亭、瞭望、祭坛、占领神龛、补给和废台有 ImageGen 文档；其余装饰按文件单独查证，未查过的一律不写合规。 |
| 渡灯、守军回应、HUD 灯图标 | FerryLantern._Draw、BoardView.Animation.AnimateFerryAnswer、ruins-c01-hud-icons.json | 灯体、火芯、光圈、旗结确定是直接画；守军举布是直接画的多边形；HUD 为手写 SVG。触发、守军退场与撤销可保留。 |
| 归属旗、临时结构、脚印/标记 | DynamicStateView.OwnerBanner / StructureMarkup 等、BoardView.Animation | 地图旗与一些临时结构后备由运行时 SVG 构图；部分标记同类。数值、阵营辨识、选中与去除仍由规则派生。 |
| 战斗 HUD、技能图标、提示与标记 | c01-hud-presentation.json、ruins-c01-hud-icons.json、TacticalHud、TacticalHudStyle、TacticalHudArt、BoardOverlay、BoardDecorations | 既有图标文件、纹理裁切、程序面板和部分矢量标记；不能靠扩展名判定。射程、地格、路线和选人是必须保留的数据界面，区分装饰和数据编码。 |
| 攻击、受击、治疗、阴影 | ActorActionAccent、ImpactPulse、HealingAura、BoardView.Impact、SpriteShadows、ValleyLight | 剑弧、碎光、冲击轮廓、治疗圈有程序画法；贴图光照与透明轮廓投影是引擎动态，不当作新美术素材。 |
| 其余正式关、原型 | data/scenes/c01-02.json 到 c01-16.json 的实际路径；c02-sector-1、c03-northern-road；art-provenance 与独立渲染候选 | 正式路径多数为 assembledGroundPath，部分旧绘景和像素引擎共用，有部件级来源记录但不等于每个文件有生成凭证。通用 DynamicStateView、HUD、战斗 FX 路径仍在，不能用 C01 的专项整改给其他关背书。其他剧本和原型不纳入本次替换。 |

证据优先顺序：当前正式资源绑定 → 可见绘图入口 → 原始生图记录/哈希 → 实机。仅在代码或截图出现的程序形状不应当作合规；没有找到原图归档也不擅自断言一定由程序画。


阶段二的现行装载与余项见 [R12 全画面复核](round-two/SCREEN-AUDIT.zh-CN.md)；本表是改造前的历史快照。
