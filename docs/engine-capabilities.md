# 查询 SRPG 引擎当前能力

本页是当前技术能力的统一参考。它区分运行时、通用界面、可视化编辑器和产品闭环，避免用“引擎支持”代替“制作人员已经能直接使用”。

> 文档类型：Reference · 状态：对应当前 `main` 分支 · 证据来源：公开类型、正式执行链路、测试和应用入口

## 如何读取状态

表格使用四种实现状态：

- **已实现**：正式运行链路可用，并有测试或应用入口
- **部分实现**：核心能力存在，但某个消费层仍缺失
- **仅数据可配**：运行时可用，编辑器没有可视化表单
- **未实现**：没有稳定的当前契约

“编辑器未覆盖”不等于“引擎缺失”。制作复杂关卡时，可以直接编写 TypeScript `LevelData` 或 schema 2 JSON，但必须经过 `validateLevel()`。

## 总体结论

当前代码已经达到可制作常规剧情战役型 SRPG 战斗的程度。单场战斗覆盖移动、交战、任务、场景、AI、成长、指挥和动态战场；跨关层覆盖节点、名单投影与版本化存档。

当前最明显的产品缺口不在战斗规则，而在制作和分发闭环：高级关卡字段缺少可视化编辑（保留但无表单），Action 回放没有产品入口，战役编辑与装备经济未建立。战斗中断存档已经打通（引擎 + 通用 UI），但战役里的战斗仍然只在关与关之间存档。

## 战斗运行时

### 回合与 Action

| 能力 | 运行时 | 通用 UI | 编辑器 | 说明 |
| --- | --- | --- | --- | --- |
| 阵营轮流行动 | 已实现 | 已实现 | 已实现（行动序选择） | `rules.turnOrder = 'side'`，`endTurn` 统一推进生命周期 |
| 个体行动序（CT/WT） | 已实现 | 已实现 | 已实现（行动序选择） | `rules.turnOrder = 'initiative'`，一次只有一个单位有行动权，HUD 显示行动序条 |
| 咏唱 / 充能延迟 | 已实现 | 已实现 | 内容包定义 | 武器 `castTurns`；锁格延迟结算，咏唱期间施法者被锁定，HUD 有咏唱条、棋盘标记目标格与倒计时；AI 会规避但**尚不会主动咏唱** |
| 单位移动后行动 | 已实现 | 已实现 | 已实现 | 菜单与提交共用合法性 |
| 键盘走格与确认 | 已实现 | 已实现 | 不适用 | 方向键/WASD 移动光标、回车等同点击；方向问的是当前棋盘的 tiling，所以八向盘和六边形盘上「左」是那块盘自己的那一步。已选落点时 A/C/H/W 仍是指令 |
| 大地图移动镜头 | 不改变规则 | 已实现 | 不适用 | 开局保持 1.25× 原比例并聚焦友军；拖拽或原生滚动平移，Ctrl/Meta 滚轮缩放；窗口变化不自动缩成全图，键盘光标移到边缘时镜头跟随 |
| 行动撤销 | 已实现 | 已实现 | 不适用 | 不能跨回合或部署确认 |
| 重新开始 | 已实现 | 已实现 | 不适用 | 从原始 `LevelData` 重建状态 |
| 战前部署 | 已实现 | 已实现 | 仅数据可配 | 开局即部署面板：编成列表、按单位高亮所属区域、光标落在同伴身上时面板点名「与〈谁〉换位」、确认部署开战 |
| 朝向调整 | 已实现 | 已实现 | 单位初始朝向仅数据可配 | 四方向 `face` Action |
| 反应姿态 | 已实现 | 已实现 | 初始姿态仅数据可配 | 反击、防御、援护 |
| 阵形切换 | 已实现 | 已实现 | 仅数据可配 | 单位面板列出该兵种声明的阵形，站不住的那条禁用并说明原因；再点当前阵形即解除 |
| 登载与卸载 | 已实现 | 已实现 | 仅数据可配 | 保留乘员身份；单位面板列出相邻载具（拒载的那条禁用并说明原因）与在载乘员，卸载在棋盘上选落点。战役已有 `c01.supply-wagon`，但尚无章节实际投入 |

### 随机与可复现

| 能力 | 运行时 | 通用 UI | 编辑器 | 说明 |
| --- | --- | --- | --- | --- |
| 种子随机源 | 已实现 | 不适用 | 仅数据可配 | 计数器式，流之间互不影响；随状态克隆与存档一起走 |
| 禁止随机的规则集 | 已实现 | 不适用 | 不适用 | `DeterministicOnlyRandom` 让越界的内容在开发期直接报错 |
| 场景随机条件 | 已实现 | 未实现 | 仅数据可配 | `{ type: 'chance', percent }`，同种子必然复现 |
| 战斗回放 | 已实现 | 不适用 | 不适用 | 关卡 id + 种子 + Action 列表重建战斗，规则／内容版本清单与初始／最终摘要验证身份和结果。它是引擎属性与证明工具，不是玩家功能：`npm run --silent sweep` 重放全部关卡，`determinism.test.ts` 用 `replayBattle` 守着分歧点 |
| 状态摘要 | 已实现 | 不适用 | 不适用 | `hashState` 覆盖状态的**全部**字段，只排除具名的两项（关卡显示名、谁在操作某一方）；顺序敏感 |
| 战斗中断存档 | 已实现 | 已实现 | 不适用 | `BattleSave`：当前 schema + 七条具名拒绝检查（含规则集身份与摘要一致性）；通用 HUD 有存/读入口，槽位由外壳注入 |

战斗结算本身仍然完全确定，但预测中的直接交锋伤害不等于包含移动及命中后效果的完整行动结果。Godot 的假设位置与执行边界见[空间预测契约](../godot/docs/COMBAT-PLACEMENT-PREVIEW-20261103.md)；单位目标的条件附效说明由战斗计划与注入的展示注册表共同投影，见[命中附效披露契约](../godot/docs/HIT-EFFECT-DISCLOSURE-20261103.md)。主击预报从同一可知伤害计划提供最多两条实际参与计算的短理由，按规则顺序输出，不把倍率解释为最终扣血比例。种子随机源的作用是让「想要命中率/暴击/随机事件」的规则集有一个不牺牲可复现性的落点。

### 移动与空间

| 能力 | 运行时 | 通用 UI | 编辑器 | 说明 |
| --- | --- | --- | --- | --- |
| 加权寻路 | 已实现 | 已实现 | 已实现 | Dijkstra，按进入成本结算；邻接由铺法决定，不再写死四方向 |
| 多移动类型 | 已实现 | 已实现 | 内容包定义 | 步行、骑乘、重装、飞行、水军等均为数据 |
| 友军穿越与敌军阻挡 | 已实现 | 已实现 | 规则仅数据可配 | 由 `RuleSet` 控制 |
| 控制区（ZOC） | 已实现 | 已实现 | 规则仅数据可配 | `rules.zoneOfControl` 开关，`UnitDef.zoneOfControl` 定半径；进入即停步，棋盘高亮敌方控制格 |
| 海拔 | 已实现 | 已实现 | 已实现 | 每格整数高度 |
| 爬升与下落限制 | 已实现 | 已实现 | 间接配置 | 由移动和空间规则解释 |
| 显式悬崖边 | 已实现 | 已实现 | 已实现 | 正交相邻边 |
| 高地伤害 | 已实现 | 已实现 | 倍率仅数据可配 | 进入伤害解释管线 |
| 直射视线 | 已实现 | 已实现 | 内容包定义武器 | 比较射线和阻挡高度 |
| 弧射与无视线武器 | 已实现 | 已实现 | 内容包定义武器 | 由武器视线策略决定 |
| 半掩体与全掩体 | 已实现 | 已实现 | 已实现 | 基础地形、结构和方向边共同投影 |
| 高地压制掩体 | 已实现 | 已实现 | 间接配置 | 高地降低一档掩体 |
| 战争迷雾 | 已实现 | 已实现 | 已实现 | 可见格和可见单位共用规则；Godot 的攻击目标、推荐评分和战斗预报使用当前已提交视野；移动可达性与实际结算仍按真实战局 |
| 隐藏格自然场景 | 已实现 | 已实现 | 场景本身仅代码可配 | 规则格与场景画布分离 |
| 八方格（对角一步） | 已实现 | 已实现 | 已实现 | `rules.grid = 'square8'`：Chebyshev 距离、八朝向；铺法与美术同四方格，编辑器无需改动 |
| 六边格 | 已实现 | 已实现 | 部分实现 | `rules.grid = 'hex'`：odd-r 偏移存储、六邻格、六朝向；棋盘按格裁切贴图、按格描边，海拔／悬崖／方向掩体也按格摆放，朝向标记转向邻格；编辑器可按当前铺法编辑方向掩体，但棋盘视图仍按存储矩形显示 |
| 自定义棋盘铺法 | 已实现扩展点 | 自动 | 数据引用 | `TacticalGrids` 注册表：一套铺法自答距离、邻接、朝向、格心与轮廓 |
| NavMesh 自由移动 | 未实现 | 未实现 | 未实现 | 当前方向主动保留离散决策 |

### 伤害与武器

| 能力 | 运行时 | 通用 UI | 编辑器 | 说明 |
| --- | --- | --- | --- | --- |
| 确定性伤害 | 已实现 | 已实现 | 内容包定义 | 相同状态与 Action 得到相同结果 |
| 可解释修正管线 | 已实现 | 已实现 | 不适用 | `DamageBreakdown.modifiers` 返回来源 |
| 伤害类型与护甲矩阵 | 已实现 | 已实现 | 内容包定义 | 通用克制层 |
| 目标标签专属加成 | 已实现 | 已实现 | 内容包定义 | 兵种身份层 |
| 剩余生命影响输出 | 已实现 | 已实现 | 规则固定 | 输出比例为 `0.5 + 0.5 × HP%` |
| 多武器 | 已实现 | 已实现 | 内容包定义 | 每件武器独立射程、资源和冷却 |
| 最小与最大射程 | 已实现 | 已实现 | 内容包定义 | 反击也使用真实射程 |
| 移动后攻击限制 | 已实现 | 已实现 | 内容包定义 | 攻城等武器可以禁止移动后攻击 |
| 武器冷却 | 已实现 | 已实现 | 内容包定义 | 按单位所属方回合推进 |
| 咏唱武器 | 已实现 | 已实现 | 内容包定义 | `castTurns > 0`：提交时锁定目标格与出手格，延迟若干行动轮后结算 |
| 弹药与资源门槛 | 已实现 | 已实现 | 内容包定义 | 玩家、单位和武器账户统一处理 |
| 单体、十字、直线、九宫范围 | 已实现 | 已实现 | 内容包定义 | 使用不可变 `CombatPlan` |
| 自定义爆炸形状 | 已实现扩展点 | 自动 | 数据引用 | `WeaponAreaShapes` 开放注册表；形状自述是否需要目标格有人 |
| 自定义常驻命令 | 已实现扩展点 | 已实现 | 数据引用 | `UnitDirectives` 开放注册表：想要哪块地、还想不想打、巡逻怎么推进 |
| 自定义资源持有者 | 已实现扩展点 | 不适用 | 声明合并 + 注册 | `ResourceSubjectKindMap` 合并类型，`DefaultResourceSubjects` 提供构建与投影 |
| 替换任一条既有规则 | 已实现扩展点 | 不适用 | 不适用 | 插件 `overrides` + `context.replace`；顺序保证消费者读到的是替换后的值 |
| 扩展点引用校验 | 已实现扩展点 | 已实现（编辑器 lint） | 已实现 | `DefaultRuleReferenceChecks`：规则包为自己的扩展点注册守卫，分别回答目录、关卡与**存档**三种文档 |
| 自定义战役节点 | 已实现扩展点 | 不适用 | 未实现（无战役编辑器） | `CampaignNodeKindMap` 合并类型 + `DefaultCampaignNodes` 注册表；通用扩展链路已有测试，商店、兵营、带检定对话等具体节点未内置 |
| 自定义棋盘战术层画法 | 已实现扩展点 | 已实现 | 不适用 | `BoardDecorations`：格线、动作点、行军线、选中与光标环 |
| 结构攻击与攻城 | 已实现 | 已实现 | 仅数据可配 | 目标结构有耐久、防御和失效状态；棋盘按规则可见的字段兜底绘制，地块读数报出名称、归属、耐久与阻挡 |
| 推拉与碰撞伤害 | 已实现 | 已实现 | 仅数据可配 | 武器效果和场景效果共用解释器 |
| 随机命中和暴击 | 明确不做 | 未实现 | 未实现 | 当前产品依赖可信预览 |

### 方位、协同与组织

| 能力 | 运行时 | 通用 UI | 编辑器 | 说明 |
| --- | --- | --- | --- | --- |
| 侧击、背刺和夹击 | 已实现 | 已实现 | 初始朝向仅数据可配 | 只对合格近战生效 |
| 自动反击 | 已实现 | 已实现 | 已实现开关 | 从可用武器选择最佳反击 |
| 防御姿态 | 已实现 | 已实现 | 初始姿态仅数据可配 | 降低一次伤害并消耗反应 |
| 借机攻击 | 已实现 | 已实现 | 规则仅数据可配 | 脱离控制区时触发，消耗该单位本回合唯一的反应；放弃还击的姿态也放弃它 |
| 援护防御 | 已实现 | 已实现 | 初始姿态仅数据可配 | 邻接友军代替目标承伤 |
| 援护攻击 | 已实现 | 已实现 | 初始姿态仅数据可配 | 邻接友军追加一次降低伤害的攻击 |
| 指挥官链接和光环 | 已实现 | 已实现 | 仅数据可配 | 半径外失效 |
| 指挥点与范围战术 | 已实现 | 已实现 | 仅数据可配 | 数据定义消耗、射程、半径和状态效果 |
| 指挥官阵亡冲击 | 已实现 | 已实现 | 仅数据可配 | 移除光环并影响链接单位 |
| 数据定义阵形 | 已实现 | 已实现 | 仅数据可配 | 需要邻接友军维持；面板显示当前阵形是否还成立 |
| 带兵容量 | 未实现 | 未实现 | 未实现 | 运输容量不等于梦幻模拟战式佣兵容量 |
| 复杂队形占位模板 | 未实现 | 未实现 | 未实现 | 当前阵形不重排单位格位 |

### 状态、士气和成长

| 能力 | 运行时 | 通用 UI | 编辑器 | 说明 |
| --- | --- | --- | --- | --- |
| 状态叠加与持续时间 | 已实现 | 已实现 | 内容包定义 | 刷新、延长和堆叠三种策略 |
| 攻防、移动和占领修正 | 已实现 | 已实现 | 内容包定义 | 全部是正式字段 |
| 周期效果 | 已实现 | 已实现 | 内容包定义 | 支持非致死周期伤害 |
| 能力标签封锁 | 已实现 | 已实现 | 内容包定义 | 例如沉默某类武器或能力 |
| 士气 | 已实现 | 已实现 | 规则开关，细节仅数据可配 | 伤害和阵亡会产生士气变化 |
| 溃退与投降 | 已实现 | 已实现 | 仅数据可配 | 单位变为保留快照的 marker |
| 尸体、复活和清除 marker | 已实现 | 已实现 | 仅数据可配 | 场景效果控制；棋盘兜底绘制——带阵亡快照的画成尸身，其余画成阵营色标桩 |
| 当关军衔 | 已实现 | 已实现 | 初始值仅数据可配 | 三档成长并进入伤害管线 |
| 职业树与自由转职 | 已实现 | 已实现 | 内容包与关卡数据 | 保留单位身份与状态 |
| 职业熟练度和掌握能力 | 已实现 | 已实现 | 内容包定义 | 当关积累，可由战役桥持久化；当前职业显示熟练度分数，已精通的旁支在转职列表上标「精通」 |
| 英雄气势与招牌武器 | 已实现 | 已实现 | 内容包定义 | 普通资源账户，不含英雄特判 |
| 装备格与物品背包 | 未实现 | 未实现 | 未实现 | 属于未来战役与内容层 |

### 经济与据点

| 能力 | 运行时 | 通用 UI | 编辑器 | 说明 |
| --- | --- | --- | --- | --- |
| 玩家、单位和武器资源 | 已实现 | 已实现 | 基础玩家资金可编辑 | 通过资源适配器访问实体账户 |
| 回合基础收入 | 已实现 | 已实现 | 已实现资金字段 | 支持任意玩家资源 |
| 据点收入 | 已实现 | 已实现 | 资金覆盖可编辑 | 地形也可自带资源产出 |
| 即时和渐进占领 | 已实现 | 已实现 | 已实现 | 渐进占领按生命比例积累 |
| 据点治疗 | 已实现 | 已实现 | 开关仅数据可配 | 地形定义治疗量 |
| 据点生产 | 已实现 | 已实现 | 内容包定义 | 检查资源、上限和占位 |
| 单位上限 | 已实现 | 已实现 | 已实现 | `maxUnitsPerPlayer` |
| 商店、库存和交易 | 未实现 | 未实现 | 未实现 | 不属于当前战斗内核 |

## 任务与场景

### 目标系统

| 目标 | 运行时 | 编辑器 | 备注 |
| --- | --- | --- | --- |
| 歼灭敌军 | 已实现 | 已实现 | `routEnemies` |
| 攻占总部 | 已实现 | 已实现 | `captureHQ` |
| 控制全部据点 | 已实现 | 已实现 | `holdAllVillages` |
| 坚守回合 | 已实现 | 已实现 | `surviveTurns`，编辑器表单只切换类型，参数能力有限 |
| 消灭指定单位 | 已实现 | 仅数据可配 | `eliminate` |
| 摧毁指定结构 | 已实现 | 仅数据可配 | `destroy` |
| 瘫痪复合目标 | 已实现 | 进度与未瘫痪部件定位 | `neutralizeComposite`；部件判定与位置由 `CompositeRules` 持有 |
| 保护单位 | 已实现 | 仅数据可配 | `protect` |
| 护送单位到区域 | 已实现 | 仅数据可配 | `escort` |
| 控制区域 | 已实现 | 仅数据可配 | `control` |
| 分数或变量互动 | 已实现 | 分数进度与可选地点定位；互动仍数据可配 | `score` 可声明 `targetZones` 引用 canonical zones；`interact` |
| 全部、任一、阶段组合 | 已实现 | 仅数据可配 | `all`、`any`、`sequence` |
| 可选目标和失败包装 | 已实现 | 仅数据可配 | `optional`、`failOn` |

目标生命周期支持激活、隐藏、完成、失败、取消和公开。玩家可以使用独立目标覆盖关卡通用胜利条件。

### 场景条件和效果

| 场景能力 | 运行时 | 编辑器 | 备注 |
| --- | --- | --- | --- |
| 回合、周期、当前玩家条件 | 已实现 | 仅数据可配 | 支持有界循环触发器 |
| 变量与组合条件 | 已实现 | 仅数据可配 | `all`、`any`、`not` |
| 单位区域、数量和生命条件 | 已实现 | 仅数据可配 | 使用稳定 selector |
| marker、事件、结构和目标条件 | 已实现 | 仅数据可配 | 读取正式语义状态 |
| 增援与召唤 | 已实现 | 仅数据可配 | `spawnUnits` |
| 撤退、复活和恢复撤退单位 | 已实现 | 仅数据可配 | 保留或恢复实体快照 |
| 倒戈和队伍变化 | 已实现 | 仅数据可配 | 单位 owner 与玩家 team 分开修改 |
| 推拉、传送和 AI 指令 | 已实现 | 仅数据可配 | 共用正式移动与指令语义 |
| 动态地形、海拔、悬崖和掩体 | 已实现 | 仅数据可配 | 修改独立空间层 |
| 动态交战禁区 | 已实现 | 仅数据可配 | 禁止攻击或全部敌对行动 |
| 结构修复、破坏和复合目标移动 | 已实现 | 仅数据可配 | 适合移动载具或大型 Boss |
| 战役语义信号 | 已实现 | 仅数据可配 | 战斗核心不解释信号文本 |
| 任意脚本执行 | 明确不做 | 未实现 | DSL 不执行不受控代码字符串 |

## AI

| 能力 | 状态 | 说明 |
| --- | --- | --- |
| 只产生正式合法 Action | 已实现 | 与玩家共用规则入口 |
| 伤害、击杀和反击风险 | 已实现 | 读取正式预测和计划 |
| 占领、生产、治疗和攻城 | 已实现 | 使用任务与资源估值 |
| 护送、保护、占区和阶段目标 | 已实现 | 通过目标顾问解释 |
| 高地、掩体、威胁和援护 | 已实现 | 读取空间和战斗投影 |
| 指挥战术、士气、阵形和运输 | 已实现 | 进入候选行动和评分 |
| `assault`、`guard`、`patrol`、`retreat` 指令 | 已实现 | 关卡或场景可动态修改 |
| 自定义能力估值 | 已实现扩展点 | 每个能力注册 `AbilityAiEvaluator` |
| 自定义目标顾问 | 已实现扩展点 | 每个目标注册 `AiObjectiveAdvisor` |
| 自定义决策项 | 已实现扩展点 | `DefaultAiIntents` 有序注册表，内置四项在 10/20/30/40，插件可插入或替换 |
| 全局多回合搜索 | 未实现 | 当前是受控候选枚举和启发式评分 |
| 联机对手或机器学习策略 | 未实现 | 不属于当前运行时 |

## 表现和界面

| 能力 | 状态 | 说明 |
| --- | --- | --- |
| 通用棋盘与 HUD | 已实现 | 不依赖具体题材包 |
| 移动、攻击、治疗、威胁和路径预览 | 已实现 | 消费引擎查询 |
| 可信战斗预测 | 已实现 | 读取 `CombatForecast` 与 `CombatPlan` |
| 题材 `ArtProvider` | 已实现 | 单位、地形、结构、图标、立绘和效果；由 `ArtDirection` 在应用组合根装配，不再全局注册。任何未认领的 id 由通用推导兜底，绝不借用另一个 id 的图（一条架构守卫禁止 `table[key] ?? table.fixedKey`） |
| 关卡 `BattlePresentation` | 已实现 | 场景画布、分层环境和题材结构；场景函数接收含当前内容目录、关卡、地图和视口的 `BattleSceneContext`，不依赖静态题材定义；`structure` / `marker` 返回 `null` 表示「无意见」，由通用推导兜底，题材无法把规则跟踪的东西藏起来 |
| 隐藏格交互 | 已实现 | 非通用表现只在交互时显示落点 |
| 场景内外边距 | 已实现 | 视觉画布可大于战术矩形 |
| 帧动画系统 | 已实现 | `FrameAnimationSystem` 管持续精灵条，`PresentationTimeline` 管有限过渡；两者有明确视图所有者，销毁会取消 RAF 并解析等待者 |
| 可选 Pixi GPU 后端 | 已实现 | `preparePixiBoardSurface()` 是唯一公开组合入口；应用拥有受管工厂，战斗 surface 只拥有场景，连续关卡共享资源但不会互相销毁 |
| 减少动态效果适配 | 已实现 | 尊重 `prefers-reduced-motion` |
| 战斗事件表现 | 已实现扩展点 | `DefaultBattleEventPresenters`：一种事件的动画与战报文案登记在一起，两半都可省略 |
| 音频系统 | 未实现 | 当前没有稳定音效或音乐端口 |
| 粒子编辑器和时间线编辑器 | 未实现 | 现有效果由代码和素材配置 |

图层的正式顺序见[战场表现系统](./presentation-system.md)。道路和地面必须进入单位下方图层，只有树冠等有意遮挡物才进入 `overUnits`。

## 编辑器

当前编辑器适合基础战术地图，不是完整场景 DSL 编辑器。

| 能力 | 状态 |
| --- | --- |
| 地形笔刷、矩形、填充和吸取 | 已实现 |
| 1×1 与 3×3 笔刷 | 已实现 |
| 海拔、悬崖和方向掩体 | 已实现 |
| 单位放置、擦除和据点归属 | 已实现 |
| 玩家名称、颜色、队伍、控制、资金和 AI 激进度 | 已实现 |
| 基础目标与规则表单 | 已实现；行动顺序选项从当前引擎安装的 `turnOrders` 注册表枚举，不写死内置 id |
| 4×4 到 64×64 缩放地图 | 已实现 |
| 撤销、重做、缩放、自动草稿和本地保存 | 已实现 |
| JSON 导入、导出和复制 | 已实现 |
| 关卡实时校验和错误标记 | 已实现 |
| 结构、指挥官和复合目标编辑 | 未实现 |
| 区域、场景触发器和覆盖层编辑 | 未实现 |
| 部署区和高级目标编辑 | 未实现 |
| 题材场景图层和素材摆放 | 未实现 |
| 战役节点编辑 | 未实现 |
| 独立应用的试玩跳转 | 部分实现 |

编辑器文档聚合会通过 `PreservedLevelSections` 原样往返它尚不能表单编辑的高级字段；生产关卡可以安全地改基础字段再导出，但高级数据仍应在内容包源码中维护，以便阅读和评审。详细边界见[关卡编辑器](./editor-guide.md)。

## 战役与持久化

| 能力 | 状态 | 说明 |
| --- | --- | --- |
| 故事、选择、战斗和结局节点 | 已实现 | 通用节点状态机；种类表开放，剧本包可合并自己的种类并注册处理器 |
| 条件和效果注册表 | 已实现 | 支持题材扩展 |
| 跨关旗标、变量、资源、关系和功能 | 已实现 | 保存在 `CampaignState` |
| 持久名单 | 已实现 | 生命、士气、军衔、职业和能力 |
| 战斗请求与结果桥 | 已实现 | 使用稳定 request ID |
| 战役存档与版本校验 | 已实现 | 当前 schema 1；开发阶段不保留旧 schema 读取路径 |
| 通用战役 UI 外壳 | 已实现 | 题材通过 adapter 提供演出、章节归属、资源标签与关卡顺序；应用显式注入 engine、art 和可选 renderer |
| 战役可视化编辑器 | 未实现 | 定义由 TypeScript 数据创建 |
| 多槽位与云存档 | 未实现 | 当前应用使用浏览器本地存储 |
| 战斗中断存档 | 部分实现 | `BattleSave` 已可存读一场战斗；`CampaignSave` 仍只在关与关之间写入，战役中的战斗尚未挂上这条通道 |
| 战斗 Action 回放 | 已实现 | 关卡 id + 种子 + Action 列表重建战斗；`replayBattle` 与 `npm run --silent sweep` 都走这条路径。战役层尚未把它接到跨关存档上 |
| 当前 schema 拒绝边界 | 已实现 | 战役、战斗和关卡文档都只接受各自当前 schema |

## 依赖注入约定

引擎里**不存在**环境内容目录：`GlobalContentCatalog`、`installContentPacks`、`DefaultBattleRuleServices`、`CoreTacticalSpace` 全部删除。内容目录由应用组合根 `createContentCatalog()` + `new ContentPackInstaller(catalog).install(...)` 建立，或在测试里由 `@empire/test-content` 建立。

在此之上：

- 依赖参数一律必填，从不使用全局默认值；漏传是编译错误
- **一条调用形状**：`f(依赖, 作用对象…, emit)`。依赖永远在前，事件通道永远在最后；两个以上服务合成一个前置端口对象（`CombatRules`、`AbilityRules`、`StatusRules`、`DamageRules`、`ZoneOfControlRules`、`ObjectiveRules`、`VictoryRules`、`ScenarioRules`、`CommanderRules`、`CareerRules`、`TurnOrderRules`、`TurnCycleRules`、`ProgressionRules`、`UnitDepartureRules`、`AiRules`、`ThreatRules`、`AiMissionRules`、`RecruitmentRules`、`ActionDispatch`、`LevelValidationRules`…）。查询不是另一种形状：`unitWeapons(content, unit)`、`createState(content, level)`、`selectUnits(content, state, selector)` 与命令同形，守卫扫描全部工作区包的每一个导出函数
- **问和做是两件函数**：查询答不上来返回 `null`，命令答不上来抛 `DomainInvariantError`；不绑定错误对象的 `catch` 不许产生返回值
- **必填参数不排在可选参数后面**：`f(state, unit, from, weapon = undefined, content)` 能编译，代价是每个调用点都要写一个 `undefined` 去够到后面那个参数。调用点上不可省的东西就不是可选的
- 端口由**消费方**声明，`BattleRuleServices` 结构化满足全部端口，因此不引入新的模块依赖边
- 表现层从会话拿到的规则集读取内容，不 import `battle-engine/data/*`
- 应用组合根负责建 catalog 和 engine，库不做环境安装

## 行为归属约定

规则不只是要注入，还要有归属。同一条规则在多处手抄，就会在增加第二种玩法时分叉：

| 问题 | 唯一归属 |
| --- | --- |
| 单位离场之后要发生什么 | `UnitDepartureHandlerRegistry`（由 `TacticalRulesPlugin` 显式组装指挥官与咏唱后果） |
| 单位回到战场时带回什么 | `returnUnitToField()` |
| AI 这一回合考虑做什么 | `DefaultAiIntents`（开放有序注册表） |
| 当前选中了什么、点击意味着什么 | `Selection`（通用 UI，每种选择自己回答；战前部署也是其中一种，不另开一套控制器） |
| 一次伤害之后要发生什么 | `resolveDamage()` |
| 一次支援治疗恢复多少 | `healAmount()`（对每个治疗者都是同一个数;要让某个治疗者更强,是注册一条盖过它的 `heal` 能力,不是往单位上挂一个键） |
| 这件武器现在能不能用 | 问 `readyWeapon()`，做 `requireReadyWeapon()` |
| 此刻这个单位还能不能反应 | `UnitEntity.canReact()` |
| 一种反应姿态是什么意思 | `Reactions`（内容注册表） |
| 此刻这个单位能不能行动 | `mayAct()` |
| 能不能给它下这条指令 | `ActionExecutionContext.commandableUnit()` |
| 战斗阶段与回合数何时改变 | `BattleLifecycle` |
| 一条指令为什么被拒绝 | 协作者抛 `IllegalActionError`，不由处理器改标签 |
| 一张开放扩展表怎么存、怎么问、怎么复制 | `KeyedRegistry` / `PriorityRegistry`（基类） |
| 一次攻击为什么是这个数 | `DamageBreakdown.modifiers`（唯一解释，其余是对它的提问） |
| 一发爆炸覆盖哪些格 | `WeaponAreaShapes` |
| 一次攻击落地之后要发生什么 | `land()`（战报、成长、附带效果、承受者气势，只此一处） |
| 这一格能不能站人 | `BattlefieldCell.admits()` / `canReceive()` |
| 一条常驻命令让单位想要什么 | `UnitDirectives`（开放内容注册表） |
| 一台引擎是怎么组装出来的 | `createBattleEngine`（唯一组装根，全程走插件） |
| 一条规则怎么被替换掉 | 插件声明 `overrides` + `context.replace`（排在引入者之后、消费者之前） |
| 内容和关卡引用的名字是否都实现了 | `DefaultRuleReferenceChecks`（开放注册表，每个扩展点自带守卫） |
| 一条指令会不会交出回合 | `ActionHandler.handsOffTurn`（由指令自述，撤销栈据此清空） |
| 一个内容包装得进来吗 | `CONTENT_CHECKS`（十三条具名检查 + 一个 `ContentInstallation`） |
| 一个组合目标由哪些目标构成 | `declaredChildObjectives`（按文档形状读，不认名字） |
| 一种战役节点是什么意思 | `DefaultCampaignNodes`（开放注册表：怎么离开、要声明什么） |
| 离场方式对名册意味着什么 | `DEFAULT_MARKER_DISPOSITIONS`（可注入表，未知按 `missing`） |
| 棋盘的战术层怎么画 | `BoardDecorations`（表现自述，而不是被问 id；从 `BoardLayout` 取格子位置） |
| 两格之间有多远、谁挨着谁、能朝哪些方向、格子画在哪 | `TacticalGrid`（铺法自答；`Board` = 地图 + 铺法） |
| 两个格子在存储上是否共边 | `sharesEdge`（悬崖边的定义，与铺法无关） |
| 一张地图的地面、海拔、归属、占领度、悬崖与方向掩体谁能写 | `MapLayers`（写入唯一入口，返回「实际变了什么」；`Battlefield` 只读） |
| 一个触发器此刻该不该响 | `ScenarioTriggerEntity.dueAt()` + `TriggerSchedule`（循环规则连报错文案一起归它） |
| 一场战斗怎么存下来、又怎么被拒绝 | `BattleSave` + `SAVE_CHECKS`（七条具名检查） |
| 一份存档是不是当前版本 | `readCurrentDocument`（战役与战斗共用） |
| 一个原始字段够不够格被读 | `storedField` + `requireStoredShape`（战役与战斗共用；两份格式各自只拥有拒绝的措辞） |
| 一份美术在画什么格子 | `TileContext`（端口自己的词汇，一处声明；`terrainPicture` 的参数） |
| 一格有多大 | `TILE` / `TILE_MIDDLE`（`board-surface.ts`；端口的坐标单位，以前是三个名字四处声明） |
| 哪些地形标签算「路」「门槛」「障碍」 | `GROUND_TAGS` + `taggedGround`（`art/ports.ts`；两个不同的问题共用这套词汇） |
| 一格地面是什么做的 | `candidateMaterial`（`candidate-01-terrain-materials.ts`；按地形 id 说材质，标签兜底） |
| 一格地面画成什么样才不接出格线 | `RuntimeTileFit`（`bleed` 治光栅缝，`inset` 治图里烤进去的边框） |
| 一个单位站在格子里的哪个位置 | `UNIT_FOOTING`（`art/shading.ts`；阵营环和朝向标记共用这一份几何） |
| 定居点周围放什么 | `CANDIDATE_SETTLEMENT_LIFE`（生活道具放在建筑旁边的空地，脚点决定与建筑的前后关系） |
| 站立图片与移动单位谁遮挡谁 | `BoardDepthOrder`（`BoardPiece.foot` 加放置原点；按 y/x、来源层、稳定序号排序；SVG、Pixi、编辑器和静态复核共用） |
| 已选单位被场景遮挡时是否显示提示 | `DrawingSelection`（现有 selected 且非 hidden）；`SELECTION_CUE_MATRIX` / `SELECTION_CUE_OPACITY` 声明共同外观，两个 surface 只投影当前帧 |
| 画在格内的身体落脚在哪 | `CELL_FOOT`（`board-surface.ts`；角色和建筑的标准接触点，不是精灵左上角） |
| 岸边和水里画什么 | `CANDIDATE_SHORE` / `CANDIDATE_RIVER_STONES`（不是任何地形的材质，是地面挨着水时会发生的事） |
| 一座桥怎么画 | `crossing`（一段桥格一份 96 单位模件，按 `lying` 以自身中心落位，不是按脚） |
| 一格在不在盘上、它在数组的哪一位 | `inBounds` / `idx`（`grid.ts`；以前各有七处和九处手写） |
| 一条量表的填充比例 | `gaugeFill`（`art/gauges.ts`；和它的颜色放在一起，两处画条的地方共用） |
| 两个坐标是不是同一格 | `sameCoord`（`grid.ts`；以前另有十七处手写，其中一处还叫同一个名字） |
| 一个扩展点被告知了什么 | `…Context` 一律全 `readonly`（读上下文，写走聚合；十一个里有四个以前不是） |
| 一份美术能画什么形状的格子 | `paintsCells`（端口一处声明：战斗拒绝，地图的图片退回按格贴图） |
| 一场战斗画在哪张场景里 | `ArtDirection.presentation`（一份美术一张场景，由组合根指定；没有 `matches` 让美术包挑关卡） |
| 一张地图长什么样，在不是战斗的画布上 | `mapScenePieces` / `terrainSwatch`（编辑器画布、关卡缩略图、地形色板三家共用；同一张场景，同一份材质表） |
| 通用美术怎么在不随机的前提下变化 | `nameHash` / `pick` / `r2`（`art/variation.ts`；坐标那一支是引擎的 `tileHash`） |
| 一份资源账户怎么被复制 | `cloneAccounts`（`unit-state.ts`；快照和转职共用一句） |
| 一条量表还剩几成 | `gaugeRatio`（`vitals.ts`；上限为 0 读作完好，而不是没有数） |
| 一条量表画成什么样、什么颜色 | `tileGaugeBar` / `gaugeColor`（`art/gauges.ts`；单位条和结构条是同一条） |
| 抛出来的东西怎么变成给人看的一句话 | `errorMessage`（`domain/errors.ts`，和它翻译的那三个错误类放在一起） |
| 编辑器没保存的草稿放在哪 | `saveEditorDraft` / `readEditorDraft`（和另外三个槽位同一层；唯一一处刻意的沉默写在那里） |
| 一份关卡怎么进出浏览器 | `downloadLevel` / `copyLevelJson` / `pickJsonFile`（`application/level-file.ts`） |
| 一个单位为什么在地形上读得出来 | `BoardPicture.relief`（端口声明,滤镜只定义一次,两个后端都读同一份 markup） |
| 格线在两种状态下多明显 | `GRID_ALPHA`（`tactical(on)` 是端口方法,两个数字归端口） |
| 大地图的滚动、边界与焦点 | `BattlefieldCamera`（HUD 留白、尺寸变化、键盘显露）；`listenForPointer` 负责 6px 拖拽/点击区分，`BoardView` 负责场景坐标到格子及 outside 地形命中排除 |
| 不规则关卡的可行走边界与画面轮廓 | 地形文档的 `outside` 标签与通行成本；`candidate01PlayableShape` 只投影同一地形，`candidate01ClipGround` 保留局部 SVG 定义供两种后端使用 |
| 一次缩放落在哪一帧 | `PresentationTimeline.perFrame`（连同它的取消义务；控制器不再自己拿 RAF） |
| 一个东西在地上投多深的影 | `groundShadow`（`art/shading.ts`；大小归调用方，深浅是三档） |
| 一个朝向要不要把图镜像 | `facesLeft`（问铺法走一步，看 x 有没有变小；铺法不认的朝向不镜像） |
| 没人指定朝向时朝哪 | `TacticalGrid.restingFacing`（铺法自答；方格是南，六边格没有南） |
| 一个兵种没写士气时上限是多少 | `DEFAULT_MAX_MORALE`（`vitals.ts`；引擎与战役桥共用） |
| 一份目标记录给出的状态 | `objectiveStatusOf`（没有 id 的目标就是没人给它建记录） |
| 状态摘要该覆盖什么 | `hashState` 的 `ignoredPath`（写「不算」的那几条路径，默认全算） |
| 谁可以持有资源账户 | `DefaultResourceSubjects`（构建持有者，并投影成事件里的引用） |
| 一次资源变动怎么播报 | `BattleResourceSystem.announce()` |
| 一个能力是不是攻击、用的哪把武器 | 能力自述 `engagement` 与 `weaponFor`，核心不按 id 猜 |
| 一个能力能拆出几条「换武器」的命令 | `AbilityDef.weaponChoices`（命令菜单按它展开；派发只收它给过的武器） |
| 一次打击覆盖哪些格、要不要有人站在瞄点上 | `weaponCoverage()` / `needsOccupant()`（形状是内容，画在哪块棋盘上由铺法决定） |
| 一个单位的字段谁能写 | `UnitEntity`（站位、士气、状态、朝向、职业……规则模块一律经它） |
| 一个指挥官记录的生命周期归谁 | `CommanderEntity`（每回合归还战术、跟随所属单位改边） |
| 某个阵形站在这里成不成立 | `formationInEffect(rules, state, unit, formation)`（问句不写状态；`activeFormation` 是它的便利式） |
| 一个单位可以下哪几条阵形命令 | `formationOptions(rules, state, unit)`（菜单、禁用理由和当前阵形的唯一来源） |
| 战前部署这一格能不能放、放下去会挤走谁 | `deploymentRefusal()`：菜单留它答 `null` 的格，指令抛它答的话；`deploymentRoster` / `deploymentSpots` / `confirmDeployment` 是同一个所有者的其余三面 |
| 能不能上这辆车、乘员能在哪下车 | `embarkRefusal()` / `disembarkRefusal()`：同样一句话，菜单当禁用理由、指令当拒绝消息；`carrierOptions` / `passengerOptions` 是它们的菜单面 |
| 一次失败是谁的错 | `IllegalActionError` / `DomainInvariantError` / `StoredDocumentError`（引擎里没有第四种，也不许抛裸 `Error`） |
| 增援落点上站着人怎么办 | `spawnUnits`：这一条不到场，后面的照常（明写的边界，不是异常） |
| 一种事件长什么样、战报怎么写 | `DefaultBattleEventPresenters` |
| 一个外壳用哪套美术、某关用哪套演出 | `ArtDirection`（应用组合根装配，provider 顺序由它决定；战役外壳把同一值转交内部战斗） |
| 站在这一格的是谁 | `unitAt`（唯一问法；棋盘读模型转交给它） |
| 一条规则载荷指向了哪些名字 | `references()` → `PayloadReferences`（效果／条件／目标自述，校验器不认 kind） |
| 一张关卡在某套规则下能不能开打 | `validateLevel(rules, level)`（文档自洽 + 规则集实现，一次问完） |
| 战役外壳此刻在哪个画面 | `StoryCampaignController.screen()`（读节点 kind 的唯一处） |
| 一个目标此刻是什么状态 | `objectiveStatusOf()`（原本三处同款表达式） |
| 目标的 id 什么时候开始一定存在 | `assignObjectiveIds` → `RunningObjective`；`inPlay()` 是唯一说明处 |
| 一条格子边画在哪 | `edgeLine(layout, …)`（悬崖在边界上，掩体在自己那格里） |
| 一条指令怎么被派发 | `BattleEngine.dispatchWithReceipt()`（唯一公开提交边界；内部转交 `applyAction`，失败统一回滚） |
| 浏览器里存了哪些自制关卡 | `storedSlot()`（唯一读取处；读不出来的槽位不允许被覆写） |
| 编辑器有哪些工具、快捷键归谁 | `EditorToolRegistry`（共用注册表基类，可 clone 后增改） |
| 一份关卡是不是当前版本 | `normaliseLevel`（深拷贝后精确拒绝旧 schema） |
| 目录有哪些内容族 | `DEFINITION_FAMILIES`（穷尽 Record，编译器守着） |
| 一个关卡文件声明了哪些名字 | `LevelDeclarations` |
| 站在这一格值多少 | `TileAppraisal`（每项考虑一个有名字的方法） |
| 一次决策共享哪些分析 | `AiTurnContext`（惰性，整体传递） |
| 界面控件声明的意图由谁应答 | HUD 与编辑器各自的意图表，适应度测试比对渲染结果 |

以上连同依赖注入约定都有架构适应度测试守着（见 `architecture-boundaries.test.ts`）。

## Native Godot capability and transition owners

The preceding TypeScript capability descriptions remain authoritative for the
original applications. This table maps the native C# implementation separately;
it does not claim that its GUI, localization or release acceptance is complete.
The native audit status is tracked in
[the native quality inventory](../godot/docs/CODE-QUALITY-AUDIT.md).

`Empire.Core.Composition.BattleEngineFactory` is the sole assembly root.
`SrpgMicrokernel` validates capability declarations and override ordering;
`KernelPluginContext` is writable only during its installation scope.
`BattleCapabilities` owns capability identity, while each implementation below
owns its rule. The engine facade consumes these resolved collaborators rather
than creating a second installation path.

| Native capability | Authoritative implementation / extension owner |
| --- | --- |
| `content` | `State.ReadOnlyContent` / private normalized `StateContent`; returned mutable definitions are detached |
| `grids` | `Geometry.GridRegistry`; each tiling owns adjacency, distance, placement and facings |
| `space` | `Tactics.ITacticalSpace` / `DefaultTacticalSpace`, installed after resolved content and grids |
| `abilities` | `Abilities.AbilityRegistry` and registered ability handlers |
| `combatModifiers` | `Combat.CombatModifierPipeline` and registered modifier policies |
| `hitEffects` | `Combat.WeaponHitEffectHandlerRegistry`; each handler owns payload admission and execution |
| `actorRefreshSystems` | `Lifecycle.ActorRefreshRegistry` / `ActorRefresh` |
| `incomeModifiers` | `Lifecycle.IncomeModifierRegistry` / `RoundIncome` |
| `statusBehaviors` | `Statuses.StatusBehaviorRegistry` |
| `progression` | `Progression.IRankProgressionPolicy` |
| `turnOrders` | `Lifecycle.TurnOrderRegistry` |
| `reactions` | `Combat.ReactionRegistry`; registered behavior owns reaction support semantics |
| `unitDepartures` | `Lifecycle.UnitDepartureHandlerRegistry` |
| `random` | `Determinism.IBattleRandomSource`; stream counter remains in battle state |
| `areaShapes` | `Combat.WeaponAreaRegistry` |
| `directives` | `Tactics.UnitDirectiveRegistry` |
| `referenceChecks` | `References.BattleReferenceCheckRegistry`, consuming actual composed catalog/registry owners |
| `saves` | `Persistence.IBattleSaveReader` / `BattleSaveReader`; document admission precedes activation |
| `actionHandlers` | `Transactions.BattleActionRegistry`; handlers own action execution and turn-handoff metadata |
| `scenarioConditions` | `Scenario.ScenarioConditionHandlerRegistry` |
| `scenarioEffects` | `Scenario.ScenarioEffectHandlerRegistry` |
| `objectives` | `Objectives.ObjectiveHandlerRegistry`; registered handlers own assessment, progress facts and target selection. Optional visible-unit locations are a detached query over committed visibility and do not alter objective counts or state; no campaign HUD consumes them yet. |
| `resources` | `Resources.BattleResources` |
| `aiObjectiveAdvisors` | `Ai.AiObjectiveAdvisorRegistry` |
| `abilityAiEvaluators` | `Ai.AbilityAiEvaluatorRegistry`; evaluators weight tactical position only |
| `aiIntents` | `Ai.AiIntentRegistry`; `DefaultAiIntents` adds action-independent mission position once to evaluator utility; `AiPlanner` selects registered intents |

Combat, forecast, damage, progression, recruitment and support consumers declare
`BattleCombatRules`, `CombatForecastRules`, `BattleDamageRules`,
`BattleProgressionRules`, `RecruitmentRules` and `SupportOrderRules` respectively.
Each contains only the collaborators that consumer reads; these are dependency
contracts, not an ambient all-engine service container. Movement receives its
parting-shot resolver explicitly before its subjects, with the event channel last.

Capabilities do not replace aggregate ownership. `Transactions.Battle` owns
transaction commit/rollback; `UnitHealth` owns health invariants and
`BattleRelocation` owns placement/capture invalidation, as detailed below.
`SupportOrders.PlanCapture` owns capture eligibility, contribution, threshold and
result: the built-in capture ability, its AI evaluator and the command HUD use the
same assessment. The native tactical-rules plugin version advances to 4, and
AI planning to 3, so outdated saves/replays are not silently reinterpreted.
AI attack utility borrows the actual primary damage recipient, remaining health
and defeat from the shared combat forecast; interception no longer values the
unharmed aimed-at unit as though it received the primary strike.
`captureContribution` is an optional independent full-health
contribution (default 100) and `captureThreshold` is the required site progress
(default 100); existing authored thresholds remain unchanged. Only hostile or
neutral sites are capturable, and unfinished progress remains owned by the map.
`TacticalCell.OwnerTurnGrants` and `RecoveryRate` derive site benefits from the
real terrain, ownership and rule configuration; `BattleLifecycle` uses them for
settlement and the HUD reads them for prospective feedback. `RoundIncome` derives
base, active commander and owned site grant sources for both settlement and the
viewer-only account tooltip (gross grants, before account capacity and rounding). `UnitHealth` owns the
exact healing amount. No UI-owned economy or capture transitions are introduced.
`RecruitmentOrders.Refusal` is the source for available cards, legal options and
commits; fee aggregation uses `BattleResources`, and AI enumerates the same options.
`SupportOrders.PlanTactic` derives allied recipients and meaningful status changes
from the same effect writer used to commit tactics. The detached projection
compares status identity, duration and stacks, not event count or attribution.
The HUD distinguishes visible recipients from actual predicted changes, still
allowing an explicitly chosen no-op to spend points. C01 binds a local defensive
tactic variant; the shared later-campaign definition is unchanged.
`BattleLifecycle` owns phase and terminal battle transitions. `BattleStateFactory`
uses explicitly composed `BattleStateRules` for initial and spawned unit admission.
`CampaignRuntime` advances campaign state; application sessions own active-session
revision and atomic view/save activation, not a second set of battle rules.
`Validation.UnitContentValidation` owns unit-type and career content consistency;
`BattleReferenceCheckRegistry.InUnit` supplies composed unit-seed rule references
shared by level validation and `BattleEngine.UnitContentIssues`. The application
`CampaignSaveAdmission` maps every persisted roster member to that unit contract,
regardless of availability or current battle bindings, before manual or automatic
resume. Generic `CampaignSave` remains the structural codec. Authored roster errors
remain campaign invariants; only saved roster diagnostics become stored-document
rejections. Neither admission path rewrites rejected progress.

`GrayFlagSession.ProjectHud` privately reuses one detached battle read snapshot per
session revision. Query collaborators borrow it read-only; no mutable snapshot is
shared with widgets, public exports or tactical-selection query caches. A complete
projection and final revision check publish the reusable read state. Exceptions or
reentrant revision changes leave no partially projected state eligible for reuse.
`Battle` remains the only battle writer; dispatch and undo revisions invalidate reads.

Presentation receives immutable/detached query projections. `ActionRefusal` carries
semantic rejection facts; `ActionRefusalText` and injected `GameText` own wording.
The revision-bound tactical interactive-cell projection is authoritative for input
and fog; asset manifests cannot independently decide gameplay eligibility.
`TacticalSelectionController` owns pinned site selection separately from transient
cursor hover, using the same selection state and existing Back transition. HUD site
instructions project canonical terrain ownership, recruitment content and
`TacticalCell.Heal`; selection never captures, heals or recruits on its own.
`BattleScreen` projects pointer hover/clicks only inside its map viewport; captured
gestures still receive releases outside it, without treating HUD space as terrain.
Registered objective handlers own immutable `ObjectiveAssessment` facts and outcomes;
`ObjectiveHandlerRegistry` projects `ObjectiveProgress` without recomputing those rules.
Registered handlers also own optional immutable active `TargetCells`; escort and control
resolve their existing canonical zones. The application removes hidden/disabled task
locations before HUD projection. `BattleScreen` may center the camera and mark these
public locations without selecting, moving, or issuing orders. No UI kind switch,
AI agenda inference, second target state, or save-schema extension is involved.
`VictorySystem` selects a `BattleConclusion`; `BattleLifecycle` alone commits it.
`BattleConclusion` owns the strict semantic codec and allowed field combinations.
`CampaignBattleResult` owns the detached result contract used by both the bridge and
campaign result admission. `BattleTextDocument`, `ObjectiveText` and `BattleText`
own authored display metadata and formatting outside Core state and hashes.
Native authored text and its PO catalog, not the frozen TypeScript oracle, own
production wording. See `godot/docs/OBJECTIVE-OUTCOME-SCHEMA.md` for the explicit
save/replay/application schema boundaries and validation evidence.

`ContentTextDocument` owns immutable presentation bindings for content families and
composed ability, reaction, resource and direction identities. `ContentText` resolves
those bindings, never gameplay definitions or raw identifiers as wording fallbacks.
Combat modifier providers own semantic kinds/facts; `BattleCombat.ModifierKinds`
declares required formatter coverage and `CombatModifierText` owns its open
presentation registry. `SessionPresentationText.Compose` is the sole default text
assembly, receiving explicit native documents and the composed engine.
Scenario effect handlers declare their emitted signal identities; `BattleTextDocument`
validates corresponding presentation bindings without interpreting effect kinds.

`StateDigest` covers every serialized field, including controller identity. Native
battle save schema 3 makes this all-field hash contract explicit; display text
lives outside state instead of relying on digest exclusions. Replay schema 4
adds explicit main-attack activation/completion facts and their event counts.
`BattleCombat.ExecutePlan` alone originates those boundaries; the native board
projects one source action and independent victim impacts. Existing snapshot
counts remain valid when continuing a save. The application envelope is schema 4
and admits only its current nested battle format. See
`godot/docs/ACTION-PRESENTATION.md` for timing, cancellation and visibility.

In the native Godot engine, `State.PendingCastSchedule` owns per-caster
membership, the due boundary, and admission and removal from the serialized
pending-cast queue. Combat still owns cast execution and events, the lifecycle
owns when to enter the resolution phase, and actor refresh reads membership
instead of deriving its own rule from the queue.

## Native Godot initiative handoff after departure

A scheduled initiative slot advances the existing battle clock. If a due cast
removes its actor before start, the slot does not announce a dead unit's
activation. The calendar rules and round income still run for the existing
clock boundary. If damage at the start removes an actor that was alive when
announced, the receipt keeps that real start and departure.

`ActionExecutionPipeline` lets the ordinary after-action and victory rules
settle first. For an accepted handoff, `BattleLifecycle` then advances past a
departed initiative actor in the same transaction, without another player
turn-end order or after-action hook. It only skips absence, not a living
actor whose cast or spent action leaves no commands. A terminal result
ends the transaction without another activation. Automatic skips are bounded
by the initially surviving roster plus the lost slot, and an invalid chain
rolls back instead of committing an unusable turn.

## Native Godot owner-turn status lifetime

`BattleLifecycle` supplies the same ordered actor ids to status processing and
actor refresh. `StatusLifecycle` selects the live unit for each id, then takes
an ordered snapshot of the attached status **instances** for that actor.
A removed actor never processes its old status list. A status detached by an
earlier tick or hook does not act a second time.

`StatusTransitions` owns application, removal, duration and exact-instance
expiry. If a rule refreshes the same attached status, that instance still
counts the current owner turn. If it removes it and applies a new one with the
same id, the new instance starts on the next owner turn. Old expiry never
targets the replacement. Status damage and death still belong to the combat
resolver. These are transient identities of the current battle draft, not
persistent ids and not an extra save field. See
[the status lifetime checks](../godot/Empire.Core.Tests/StatusLifetimeChecks.cs).

## Native Godot round income

The engine exposes one `RoundIncome` plan for both account/site forecasts and
the owner-turn settlement. Its value projections distinguish active commander,
base and controlled site grants. `TacticalCell.OwnerTurnGrants` owns terrain and
mission-override facts; the plan does not invent sources or store balances.
`BattleLifecycle` chooses who receives income and when, after current statuses
and before actor refresh.

Named, versioned plugins may require `BattleCapabilities.IncomeModifiers` and
register a pure `IncomeModifier`. Systems receive the read-only source and the
previous proposed amount, execute by ascending priority then ordinal id, and
must return a finite, non-negative amount. They cannot credit accounts or emit
events. A commander without a live unit and sites held by other sides do not
contribute to the owner’s plan.
The installed registry is sealed; it has no mutable world or independent save
format. Neutral site inspection shows authored production without player bonuses.

Settlement resets the active commanders' commitments, then grants commander
income and base-plus-site income as two ordered batches.
`BattleResources` still owns rounding, capacity, account writes and only the
actual credited amount in each event. HUD previews are nominal, not promises of
credited balances. Use [the income checks](../godot/Empire.Core.Tests/RoundIncomeChecks.cs)
to witness half-point rounding, full accounts, ordered modifiers, invalid
proposals, exact replay and undo across a refused turn.

## Native Godot actor refresh

`BattleCapabilities.ActorRefreshSystems` is an engine-local, ordered rules registry.
The default rules plugin contributes the registry. A named, versioned plugin
declares that capability in `requiresCapabilities`, then calls
`context.Require(BattleCapabilities.ActorRefreshSystems).Register(system)`.
A replacement declares the override and uses `context.Replace` with a cloned,
modified registry. The factory seals registration before play. Systems run by
ascending finite priority, then ordinal id, not by installation order.

- `BattleLifecycle` captures the ordered ids in the side or initiative turn
  after due casts. It resolves overlays, statuses and the existing income phase
  first. `ActorRefresh.Resolve` looks each id up again, skipping departed or
  transferred actors, then finishes before the scenario's turn-start hook.
- Each system sees value-only `ActorRefreshComponents` (identity, owner,
  location, action clock and recovery source) and the previous `RefreshRequest`.
  Core cooldown (100), readiness (200) and site recovery (300) propose changes.
  Contributions must be pure: no stored counters, battle draft or event channel.
  The projections are ephemeral, not a second mutable world or save format.
- `ActorRefresh` validates proposals, including the unresolved cast lock, then
  commits once per actor in the existing battle transaction. Invalid proposals
  reject the entire action. `TacticalCell.RecoveryRate` owns site eligibility;
  `UnitHealth` owns the HP bound and change. Only a positive applied gain emits
  one `regen`. The HUD's `PreviewRecovery` runs the same plan at a proposed
  stop, using current HP and the spent action after a wait. It does not simulate
  future actions or status ticks.

See [the native refresh checks](../godot/Empire.Core.Tests/ActorRefreshChecks.cs)
for composed, reordered rules, admission, rollback, undo and replay examples.

## Native Godot health ownership

The earlier TypeScript tables retain their original scope. In the native
C# engine, live-unit health has one owner: `Empire.Core.State.UnitHealth`, backed
by the existing serializable unit `JsonObject` and the engine's canonical
`ReadOnlyContent`. It owns finite non-negative damage/heal inputs, canonical
health bounds, restore strength, and health-preserving type changes. This is not
a blanket replacement of the TypeScript `UnitEntity` mapping: native relocation,
disposition and the other unit fields have separate owners and scope.

- `BattleDamage` asks `UnitHealth.Damage` for the numerical transition, then owns
  death, markers, passenger/commander/cast aftermath and ordered events.
  Native actor hit clips consume positive committed unit damage reports; only
  the explicit death event starts a terminal clip/removal. Clip bindings and the
  existing receipt timeline own visual sampling, not health or a second death
  state. All current hit/death bindings explicitly reuse static trusted art.
  `BattleConclusion` owns the winning team; native `gameOver` presentation selects
  only its visible surviving After actors for concurrent `celebrate` clips on the
  existing receipt clock. The full receipt remains the result-window gate. Current
  celebration bindings hold trusted idle art for the old 220 ms terminal beat;
  they are static placeholders, not newly accepted artwork.
- Registered healing abilities and `ActorRefresh` use `UnitHealth.Heal`.
  `TacticalCell.Heal` owns the battlefield's terrain/overlay healing read fact.
  Owner-turn recovery feedback reads the emitted actual `regen` amount; text and
  animation share the two-snapshot visibility policy, without writing health.
  See [regeneration feedback](../godot/docs/REGENERATION-FEEDBACK-20261103.md).
- `CareerRules` selects the new type and preflights `UnitHealth` before spending
  resources; the same owner applies the health-preserving type change.
- `BattleUnitReturn` owns identity/reset/return events and uses
  `UnitHealth.RestoreHealth`. Explicit strength must be finite, positive and no
  greater than the catalog maximum before rounding. Omitted strength preserves
  a valid living snapshot exactly. Scenario revival supplies its canonical
  maximum-health ratio explicitly; withdrawn returns preserve their snapshot.

Invalid negative/non-finite damage, invalid return strength, dead/over-maximum
career health and invalid type maxima now fail rather than inheriting source
clamping or partial mutation. These are intentional native contract changes,
not compatibility adapters. Valid gameplay still uses exact source-oracle state
and event comparisons. Seeds, campaign-to-level projections and detached combat
forecasts are not live-unit transition writers.

Reproduce the external-consumer/invariant checks and four compiling semantic
negative controls with `bash tools/godot/health-transition-checks/run.sh --verify-guard`.
Affected source parity suites are `damage-checks`, `lifecycle-checks`,
`progression-checks`, `transport-checks` and `scenario-checks` under `tools/godot`.
Full campaign/all-level replay remains the integration gate.

## Native Godot relocation ownership

Native keyboard object focus consumes the selected command's canonical
`TargetSubjects`; it does not re-derive attack subjects from capturable terrain.
Inspection reads `FormationRules.Active` for the inspected unit, while command
menus retain `FormationRules.Options`. Neither presentation read owns a battle
transition. See [tactical subject regressions](../godot/docs/TACTICAL-SUBJECTS-20261103.md).

Native attack-position previews have one spatial owner:
`BattleCombat.PreviewAttack` clones the complete state once, uses `BattleRelocation`
and `UnitDisposition` to project the attacker's destination/facing, then reuses
the existing combat plan builder. HUD, tactical selection and AI consume this
same query. This does not simulate a movement path or mutate the live battle;
execution, stored cast origins and parting-shot geometry keep their existing
contracts. See [the reproduced placement defect and scope](../godot/docs/COMBAT-PLACEMENT-PREVIEW-20261103.md).

`Empire.Core.Tactics.BattleRelocation` is the native owner of unit placement and
capture invalidation. `MoveUnit` validates an on-field occupant's origin and
destination before clearing origin tile capture and changing position/unit
capture. `RemoveUnit` invalidates origin capture without rewriting the historical
unit snapshot; `RemoveForEmbark` creates a detached boarding snapshot with unit
capture reset. `BattleDamage` retains departure aftermath and event ordering.

Voluntary movement, forced movement and teleport use the same live transition.
Their callers still explicitly own facing, readiness, patrol advancement,
parting shots and events. Deployment swaps and return/passenger snapshot entry
use distinct placement operations: they reset unit capture but must not erase
map capture at a snapshot's old location. The original TypeScript owners remain
`BattleAggregate` and `UnitEntity`; this native boundary is not a compatibility
wrapper or a second gameplay path.

`bash tools/godot/relocation-checks/run.sh --verify-guard` exercises the external
aggregate contract and all canonical callers, with four compiling semantic
negative controls. Tactical, deployment, combat, damage, transport and scenario
source comparisons preserve normal gameplay and event-time snapshots.

## 工程质量

| 能力 | 状态 | 说明 |
| --- | --- | --- |
| TypeScript 整仓类型检查 | 已实现 | `npm run typecheck` |
| 战斗规则单元和契约测试 | 已实现 | 覆盖领域、扩展、三题材契约和 AI |
| 应用 DOM 挂载测试 | 已实现 | 游戏、编辑器、Demo 和体验入口 |
| 架构依赖测试 | 已实现 | 无环、包边界、组装根唯一性、入口面、行为归属、调用形状、战斗界面归属、通用美术兜底、渲染器端口、题材样式归属、同一答案只写一处、量表读数只算一处、抛出物只翻译一次、样式表无死规则、依赖写在声明里、类型洗白只许一处（`x!`、`as never`、`as unknown as` 三种写法同一条守卫）、地面阴影只定一处、浏览器槽位只在一层、图层外观归端口、单位落脚点只写一处、裁剪元素不许挂滤镜、一格有多大只说一次、一种颜色只写在一个绘制模块里、上下文对象一律只读、两格是否同一格只问一处、格子在不在盘上与在哪一格只问一处、文档链接必须指向存在的文件、`readonly` 字段连内容一起冻、算出来的答案必须有人读、一条规则叫什么只由规则集回答、不许把不能断的名字写成裸文本、每个测试文件都必须整份跑、无字控件也要有名字、规则里不许有任何东西由 locale 决定、跳转不许跳回自己那一页；断言、朝向、调用形状扫描全部工作区包，错误静默还包含四个应用入口 |
| 全关卡不变量巡检 | 已实现 | 十六章 × 三档 AI，每条指令后校验整份状态，并抽查存档往返与撤销重演 |
| 界面意图完整性测试 | 已实现 | HUD 与编辑器渲染出的每个 `data-act` / `data-field` 都有人接 |
| 关卡校验与 AI 冒烟 | 已实现 | 内置关卡自动推演 |
| 战斗热路径 benchmark | 已实现 | `npm run bench:core` |
| 四应用构建 | 已实现 | `npm run build` |
| 单文件体验包 | 已实现 | `npm run build:experience` |
| GitHub Actions CI | 未实现 | 仓库当前没有 `.github/workflows` |
| 产品遥测和平衡数据采集 | 未实现 | 仍需为种子玩家体验建立 |

## 适合当前引擎的内容规模

引擎可以承载小型到中型剧情战役型 SRPG：单关几十个单位、离散中型地图、多个目标和若干动态阶段。现有性能基准和 UI 没有证明它适合数百单位实时调度、大世界流式地图或网络同步。

如果关卡规模超过当前体验关卡，应先测量以下指标：

- 创建状态耗时
- 每个单位移动场和威胁场耗时
- AI 单回合候选数量与耗时
- SVG 节点数量和重绘耗时
- 素材解码和单文件包体积
- 玩家完成一回合的实际时间

## 相关文档

- [战斗系统设计](./combat-system-design.md)
- [战斗引擎架构](./combat-engine-architecture.md)
- [关卡数据格式](./level-format.md)
- [关卡编辑器](./editor-guide.md)
- [战场表现系统](./presentation-system.md)

## Native live unit ownership

`State.BattleUnitOwnership` owns live allegiance changes and the attached
commander's owner projection. It resolves the destination player and preflights
the complete unit/commander set before writing. Scenario transfer retains its
own readiness and event policy; returned-unit restoration retains its own health,
placement and reset policy. Detached spawned units pass the same ownership
admission before insertion and `nextUnitId` advancement. Initial campaign/level
seeds, cast/marker snapshots and neutral structure ownership are distinct facts,
not alternate live unit transfer paths.

Synchronizing an attached commander's owner on a scenario transfer intentionally
repairs the previous split state; it is not claimed equivalent to that old defect.

## Native dependency and presentation composition

`Engine.BattleEngine` is the generic native rules facade;
`Campaign.GrayFlagCampaignPolicy` owns only GrayFlag campaign policy. Consumer-owned
ports declare actual dependencies for combat, tactical commands, movement, deployment,
resources, persistence, validation, AI and campaign projections. Resource defaults
are explicit at composition, not installed by a parameterless library constructor.

`Application.SessionPresentationText.Compose` owns the default text assembly,
including the open `BattleEventText` registry. Both fresh and restored sessions
consume that same injected registry. `BattleSessionRules`, `CampaignApplicationRules`
and `BattleScreenRules` declare their real consumers' dependencies; the screen's
session is statically `ITacticalBattleSession`, without a runtime cast or alias.

`tools/godot/format-native.sh --check` enforces the repository C# whitespace policy.
`verify-native.sh` is the current native acceptance command; the repository CI
remains a separate TypeScript check, not evidence of a native CI pass.

## Native board surface and visual contacts

`Presentation.BoardProjection` owns the detached rendering surface derived from the
composed grid, canonical elevation, cliff edges and playable cells. Ground meshes,
standing contacts, movement animation, tactical overlays, camera targets and pointer
picking consume that projection. Its explicit `BoardPlane` registration also owns visual
direction vectors and camera-depth ordering; upright sprites are not skewed. The campaign
composes the dimetric basis; the independent painted-pass sample composes measured image registration. It does not change
movement or author new cliffs. `BoardView` resolves opaque sprite hits in that render
order before surface hits, without changing command legality.
Visible surface triangles and their one-camera-depth-pixel patches share the same
geometry. Contact-dependent partitions batch empty depth intervals without losing
interleaving; movement prepares its crossed depths once before animation. Backfacing surface fans remain available for logical contact projection,
but are not rendered or picked. `ProjectedGround` owns the temporary ground viewport
and its meshes borrow the viewport texture until teardown.

`AssetCatalog` and `EnvironmentCatalog` own authored placement anchors and visual
foreground contacts. These are distinct art facts, not tactical occupancy. The
shared `SpriteGroundContact` transforms the foreground point for painter depth;
`BoardView` orders terrain, actors and props against the same surface bands. See
[asset contact contract](../godot/docs/ASSET-GROUND-CONTACT.md).

`BoardGroundView` is the board consumer's ground representation contract. `TerrainView`
owns material/mesh ground; `PaintedGroundView` owns fixed, uniformly scaled illustration
ground and refuses unregistered terrain changes. `BoardView` owns node replacement and
authored-subtree transfer. Ground nodes borrow ResourceLoader textures. The sample's
`PaintedGroundDocument` owns image registration and an exact canonical-level source hash,
not a second navigation map. `PaintedBattleSample`, configured by an explicit painted scene definition, is an application composition
entry using the existing engine/session/screen. See [painted sample](../godot/docs/PAINTED-PASS-SAMPLE.md).


The painted three-bridge scene uses the same composition entry with explicit content,
level, text and save resources. `PaintedGroundDocument.Occluders` owns only authored
foreground polygons, image-space front contacts and canonical-cell references.
`PaintedGroundView` samples their unchanged UVs from its borrowed mother texture.
`StandingVisual` exposes visible geometry and contact to `BoardView`, which remains
the sole draw-order/body-hit owner for both sprites and painted polygons. Navigation,
bridge admission, capture and healing remain composed domain rules, not polygon tests.
`StructureArtBinding` explicitly binds normal/captured/damaged/destroyed appearances;
`DynamicStateView` projects HP into those appearances and removes destroyed-body hit
interception. `GrayFlagSession.Hud` renders structure forecasts from `BattleCombat`'s
actual plan rather than calculating damage. See
[three-bridge sample](../godot/docs/THREE-BRIDGES-SAMPLE.md).

### Native structure lifecycle (2026-10-22)

`BattleCombat` is the sole live structure HP/availability writer. Its damage,
explicit disable, and repair operations are consumed by combat and scenario
commands; the action transaction owns commit/rollback and event accounting.
Disable retains HP and ownership and emits `structureDisabled` only on the live
available-to-disabled transition. Repair emits `structureEnabled` on reactivation,
including a full-HP repair that emits no `structureRepaired` event. Destruction
retains its distinct `structureDestroyed` event. Presentation derives logical
Destroyed/Disabled/Damaged/Captured/Normal from that state, never writes it, and
hides active decorations for unavailable structures.

The native c01-03 routes disable rather than deal scripted damage. One once-only
scenario rule frees oathbound units on disabled OR destroyed state. It does not
add a victory condition or reverse liberation on repair. See
[the native contract and asset limitation](../godot/docs/STRUCTURE-LIFECYCLE.md).

Native ordered combat feedback ownership and formal displacement regressions: [displacement feedback](../godot/docs/DISPLACEMENT-FEEDBACK-20261103.md).

### Native nonweapon recipient inspection

`GrayFlagSession.ProjectHud` projects visible admitted nonweapon unit targets'
identity and current HP while the acting unit remains pinned. The existing
selection controller owns the preview, and `BattleScreen` owns its map-to-HUD
pointer handoff. This is recipient inspection, not another healing rule or
predicted-effect owner. Formal C01-12 evidence and native boundaries are recorded
in [`HEALING-TARGET-HUD-20261103.md`](../godot/docs/HEALING-TARGET-HUD-20261103.md).

### Native standalone structure inspection (2026-11-05)

`TacticalSelectionController` owns the selected structure coordinate independently
of the transient cursor. `SelectionQueries.HasStructure` projects revision-bound
canonical presence, including disabled structures and ruins; it does not replace
combat target legality. Pointer inspection requires an actual `Object` hit, while
explicit keyboard navigation may focus known structures. Visible unit, recruitment,
site, reachable movement and armed-command priorities are retained.

`GrayFlagSession.Hud` reads current HP, ownership and properties for that selected
coordinate; the dossier does not cache a second inspection target. Hovering another
unit or crossing into the HUD cannot change the selected subject. Closing the
dossier preserves selection, while Back, rebinding and command completion use the
controller's existing reset lifecycle. Map art, picking, structure availability,
battle rules and persisted data are unchanged.

`BattleScreen` owns entry from map input into the HUD focus chain. When no
control is focused, a fresh Tab or Shift+Tab asks Godot for the next or previous
valid control within the screen. Once entered, Godot owns traversal; dossier and
system popups retain their own focus. This does not select actors or dispatch
orders. Escape first returns focus to the map, then follows the existing Back
operation on a subsequent press.

### Native commander-tactic preview (2026-11-05)

`Empire.Core.Orders.SupportOrders` owns commander availability, legal centers,
resource costs, range, radius, ordered effects and eligible allied recipients.
`PlanTactic` is a read-only projection of those facts. Query and commit share the
same recipient selector and grid strategy. Execution selects recipients after the
existing resource and tactic-use announcements; AI enumerates read-only plans. An eligible recipient
is not a promise of a state change, and an ineffective tactic still costs its
ordinary resources.

`GrayFlagSession.Hud` projects that plan through the session's current visibility
boundary and localized `PlannedEffectText` composition. Weapon hits and commander
tactics share effect-payload interpretation, but retain their distinct conditional
wording. The existing forecast panel and scrollable dossier render the projection;
neither enumerates radius cells nor calculates who receives effects.
`TacticalSelectionController` owns the preview target and retains it while reading
the HUD. Only the live admitted hit may confirm an order. Window leave, cancellation,
rebinding and command completion retain their existing reset semantics. This adds
no map overlay, gameplay transition, persisted field or alternative effect writer.

### Native campaign-button publication (2026-11-05)

`CampaignButtonActivation` owns when a native campaign button publishes its
intent: after current input dispatch, if its original input target and owner are
still live, bound and enabled. Leaving the tree invalidates already queued input,
including a detach/re-add before dispatch completes. It has no campaign fact or
business transition. Menu/story/staging/result owners retain their existing
single-submission and binding guards; canonical rules and persistence still run
through the application owner. The tactical HUD's revision/row admission remains
separate. This prevents touch-emulated mouse dispatch from visiting a navigation
control synchronously detached by its own `Pressed` callback.
