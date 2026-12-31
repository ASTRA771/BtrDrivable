## BTR Drivable {.tabset}

### 中文

**能开、能打的 BTR-82A，自带空投系统和两个 Prapor 任务。**

BTR Drivable（v1.2.1）为 SPT 5.0 加入一台可驾驶、可开火的 BTR-82A。完成简短的 Prapor 任务线解锁信号物品，呼叫伊尔-76 空投，然后驾驶它行驶、开火并探索。

**特性**
- **可驾驶 BTR-82A** — 8 轮独立悬挂、爬坡、碰撞与落地物理；`F` 上下车。
- **武器** — `1` 选择 2A72 主炮，`2` 选择 PKTM 机枪，鼠标左键开火；右键开镜/关镜，开镜时滚轮缩放。
- **车辆状态显示** — HUD 跟随游戏语言显示中文或英文，显示车体、燃料与弹药；`ShowHud` 可单独开关。
- **车体防护** — 硬核模式下，只有 5 级以上子弹能伤害 BTR 车体。
- **硬核模式与无敌模式** — 由 `HardcoreMode` 控制：开启为硬核模式，关闭为无敌模式（无限资源）。
- **加油** — 背包携带金属燃料桶或野营燃料桶，上车后按住 `R` 抽油补给。
- **F12 自定义** — 可调整按键（含紧急维修与地形图撤离键位）、准星、相机、HUD 开关与位置、硬核/无敌模式。
- **开镜光学** — 开镜时按 `N` 切换夜视与热成像；自带激光测距读数。
- **车体损毁** — 耐久归零后车辆损毁并爆炸。
- **空投** — 发射信号棒或信号弹呼叫伊尔-76 空投，每局一次。
- **任务与本地化** — 两个 Prapor 任务，提供英文和中文文本。
- **PIT FireTeam 兼容** — 可选，AI 队友自动上下车。
- **车库** — 物品栏顶栏的「车库」按钮打开 3D 展示间（完成「铁皮罐头 - 2」后解锁）：左侧切换 4 种外观（带预览缩略图，下次生成生效），鼠标滚轮缩放。
- **组件升级** — 车库底部可用卢布购买 10 项升级：发动机、传动装置、加固装甲、大型油箱、紧急维修（按住 `G` 5 秒回复 25% 耐久，冷却 30 秒；键位可在 F12 修改）、方向机、高低机、夜视仪、热成像、地形图（在载具内按住 `E` 5 秒直接撤离战局；键位可在 F12 修改）。

**操作**
WASD 驾驶 · 鼠标控制视角与炮塔 · `1` 主炮 · `2` 机枪 · 左键开火 · 右键开镜/关镜 · 开镜时滚轮缩放 · `N` 夜视/热成像 · 空格手刹 · `L` 车灯 · `H` 鸣笛 · `R` 抽油补给 · 按住 `G` 紧急维修 · 按住 `E` 撤离（需地形图） · `F` 上下车（`G` / `E` 键位可在 F12 修改）

**任务**
- **铁皮罐头 - 1** — 需要等级 ≥14，并完成 Peacekeeper 的「无中生有 - 储备站」（Revision - Reserve）。上交战局中找到的坦克电池、军用电路板、Iridium 军用热成像模块和军用转速计各 2 个。
- **铁皮罐头 - 2** — 需要先完成铁皮罐头 - 1，且等级 ≥14。上交 10 发战局中找到的 OFZ 30x165mm 炮弹和 500 发任意 7.62x54R 子弹（子弹不要求战局中找到）。
- 完成 **铁皮罐头 - 2** 后解锁 Prapor 的信号棒（200,000 卢布）与信号弹购买。

**注意事项**
- 请在开阔且远离地图边界的位置发射信号；每局只能呼叫一次空投。
- 玩家在 BTR 内会被隐藏并受到保护。
- 前置：SPT 5.0 / EFT 1.3.5.48982、BepInEx 6 (IL2CPP)、WTT-ServerCommonLib 4.0.0+。
- 安装：将 `BepInEx` 和 `SPT_Runtime` 复制到游戏根目录，然后重启 SPT 服务端。

**AI 免责声明**
开发中使用了 AI 辅助工具进行代码编写、问题排查、文本润色和文档整理。最终内容由作者审阅并负责。模组不包含任何 AI 服务、外部网络请求或数据收集功能。

### English

**A drivable, shootable BTR-82A — with its own airdrop and two Prapor quests.**

BTR Drivable (v1.2.1) adds a usable BTR-82A to SPT 5.0. Unlock its signal items through a short Prapor quest line, call in an Il-76 airdrop, then drive, shoot and explore.

**Features**
- **Drivable BTR-82A** — 8-wheel suspension, slope climbing, crash and landing physics; `F` to enter/exit.
- **Weapons** — `1` selects the 2A72 main gun, `2` selects the PKTM machine gun, LMB fires; RMB toggles the scope, and the mouse wheel zooms while scoped.
- **Vehicle status display** — HUD displayed in Chinese or English following the game language, showing hull, fuel and ammo; `ShowHud` toggles it independently.
- **Hull protection** — in hardcore mode, only rounds above class 5 can damage the BTR hull.
- **Hardcore & invincible modes** — controlled by `HardcoreMode`: on is hardcore mode, off is invincible mode (infinite resources).
- **Refuelling** — carry a Metal fuel tank or Jerrycan in your inventory and hold `R` in the BTR to refuel.
- **F12 customization** — keys (including the emergency repair and terrain map extraction keys), reticle, camera, HUD toggle/position and hardcore/invincible mode.
- **Scoped optics** — press `N` while scoped to cycle night vision and thermal; includes a standard laser rangefinder readout.
- **Hull destruction** — when durability reaches zero the vehicle is destroyed and explodes.
- **Airdrop** — fire the signal stick or flare to call an Il-76 airdrop; one call per raid.
- **Quests & localization** — two Prapor quests with English and Chinese text.
- **PIT FireTeam compatibility** — optional; AI teammates automatically board and exit.
- **Garage** — the "Garage" button on the inventory tab bar opens a 3D showroom (unlocked after completing "Tin Can - 2"): four paint variants on the left with preview thumbnails (applied on next spawn), mouse-wheel zoom.
- **Component upgrades** — buy 10 upgrades with roubles at the bottom of the garage: Engine, Transmission, Reinforced Armor, Large Fuel Tank, Emergency Repair (hold `G` for 5s to restore 25% hull, 30s cooldown; rebindable in F12), Turret Traverse, Turret Elevation, Night Vision, Thermal Imaging, Terrain Map (hold `E` for 5s inside the vehicle to extract from the raid; rebindable in F12).

**Controls**
WASD drive · Mouse look/turret · `1` main gun · `2` machine gun · LMB fire · RMB toggle scope · Wheel zoom while scoped · `N` night vision/thermal · Space handbrake · `L` lights · `H` horn · `R` refuel · hold `G` emergency repair · hold `E` extract (Terrain Map) · `F` enter/exit (the `G` / `E` binds can be changed in F12)

**Quests**
- **Tin Can - 1** — requires level 14+ and Peacekeeper's "Revision - Reserve". Hand over found-in-raid tank battery, military circuit board, Iridium thermal vision module and military gyrotachometer (2 each).
- **Tin Can - 2** — requires Tin Can - 1 and level 14+. Hand over 10 found-in-raid OFZ 30x165mm shells and 500 rounds of any 7.62x54R ammo (no FIR requirement).
- Completing **Tin Can - 2** unlocks Prapor's signal stick (200,000 roubles) and signal cartridge purchases.

**Notes**
- Fire the signal in an open area away from the map boundary; one airdrop per raid.
- The player is hidden and protected inside the BTR.
- Requirements: SPT 5.0 / EFT 1.3.5.48982, BepInEx 6 (IL2CPP), WTT-ServerCommonLib 4.0.0+.
- Install: copy `BepInEx` and `SPT_Runtime` into the game root, restart the SPT server.

**AI Disclosure**
AI-assisted tools were used for code drafting, debugging, text polishing and documentation. The author reviewed and is responsible for the final release. The mod contains no AI services, network calls or data collection at runtime.

### 预览 / Preview

![Preview 1](https://raw.githubusercontent.com/ASTRA771/BtrDrivable/main/preview%20%282%29.gif)

![Preview 2](https://raw.githubusercontent.com/ASTRA771/BtrDrivable/main/preview%20%283%29.gif)

![Preview 3](https://raw.githubusercontent.com/ASTRA771/BtrDrivable/main/preview.gif)

{.endtabset}
