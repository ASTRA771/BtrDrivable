# BTR Drivable v1.0.0

适用于 SPT 4.1.6 / EFT 0.16.9.5.40743 的 BTR-82A 可驾驶载具 Mod。模型、音效与基础动画全部使用游戏本体自带资源，不依赖其它载具 Mod。

## 内容

- **可驾驶 BTR-82A**：通过 BTR 空投信号物品召唤空投获得，靠近侧门按 F 上车/下车。
- **操控**：WASD 驾驶、鼠标控制追尾视角与炮塔、方向键备用、空格手刹、L 车灯、H 鸣笛、N 切换夜视（GPNVG-18 四眼效果）/热成像、滚轮缩放（灵敏度随视野比例缩放）。
- **武器**：右键 PKTM 7.62x54R 机枪（SNB），左键 AGS-30 30x29 榴弹（VOG-30，碰即炸）；红色曳光弹、枪口火光、原版枪声；准星样式与颜色可配置。
- **悬挂与物理**：8 个车轮分别独立探测地面并施加弹簧阻尼力，车身高度、俯仰与侧倾由 8 轮接触力与力矩自然拟合坡面；低矮斜坡与起伏地形可正常攀爬，陡壁与墙体阻挡并触发反弹、车身晃动、镜头震动与撞击音；驶出悬崖后腾空并按重力下落，落地回弹；转向带惯性。
- **车灯**：前圆灯与矩形尾灯自发光。
- **BTR 空投召唤**：克隆的两件信号物品（Prapor 商店获取）、发射后约 5 秒运输机抵达、完整投送与三伞三角空投、落点自动选点、单局一次限制。
- **任务**：Prapor 任务「铁皮罐头 - 1」「铁皮罐头 - 2」，完成后续解锁信号棒兑换与信号弹购买。
- **保护**：车内玩家免伤、无受击反应、隐藏玩家模型；不修改原版物品、任务、空投与 BTR 逻辑。

## 前置

客户端插件：
- SPT 4.1.6 客户端 / EFT 0.16.9.5.40743
- BepInEx 5（含自带 HarmonyX）
- 无其它客户端 Mod 依赖（可选兼容 Use Items Anywhere）

服务端模组：
- SPT 4.1.6 服务端
- WTT-ServerCommonLib（com.wtt.commonlib 3.0.8+）

## 安装

将压缩包内的 `BepInEx` 与 `SPT_Runtime` 文件夹覆盖到游戏根目录，重启一次 SPT 服务端，再进入游戏。

## 配置

首次运行后生成 `BepInEx/config/com.astra.btrdrivable.cfg`，仅包含两个分组：

- `[1. Keys]`：车灯、鸣笛、夜视/热成像、手刹与炮塔备用方向键。
- `[2. Crosshair]`：`ShowCrosshair`、`CrosshairColor`、`CrosshairOpacity`、`CrosshairZeroDistance`（默认 50m）。

其余驾驶、镜头、悬挂、武器与空投参数均为内置默认值，不在配置菜单中显示。

## English

BTR Drivable v1.0.0 adds a drivable BTR-82A to SPT 4.1.6 / EFT 0.16.9.5.40743. All models, sounds and base animations come from the base game; no other vehicle mod is required.

### Features
- **Drivable BTR-82A**: delivered via BTR airdrop signal items; press F near the side door to enter or exit.
- **Controls**: WASD to drive, mouse for the chase camera and turret, arrow keys as turret fallback, Space handbrake, L lights, H horn, N cycles night vision / thermal, mouse wheel zoom.
- **Weapons**: RMB fires the PKTM 7.62x54R machine gun; LMB fires the AGS-30 30x29 grenade launcher (VOG-30, impact fuze); red tracers, muzzle flash and original gun sounds; configurable reticle color, opacity and zero distance.
- **Suspension & physics**: independent 8-wheel raycast suspension with spring and damper forces; body pitch and roll follow terrain contact; walls and steep obstacles block the vehicle with crash feedback; airborne gravity and landing bounce; steering inertia.
- **Airdrop**: two custom signal items available from Prapor; the transport aircraft arrives about 5 seconds after launch and delivers the BTR under three parachutes to a validated in-map drop site; one request per raid.
- **Quests**: Prapor's "Tin Can - 1" and "Tin Can - 2" unlock the signal stick barter and signal cartridge purchase.
- **Protection**: the player is hidden and protected inside the vehicle; original items, quests, airdrops and BTR logic remain untouched.

### Requirements
- Client: SPT 4.1.6 / EFT 0.16.9.5.40743 and BepInEx 5 (with HarmonyX). No other client mods are required; Use Items Anywhere is supported optionally.
- Server: SPT 4.1.6 and WTT-ServerCommonLib (com.wtt.commonlib 3.0.8+).

### Installation
Copy the `BepInEx` and `SPT_Runtime` folders from the archive into the game root, restart the SPT server once, then launch the game.

### Configuration
`BepInEx/config/com.astra.btrdrivable.cfg` contains only two sections: `[1. Keys]` and `[2. Crosshair]`. All other driving, camera, suspension, weapon and airdrop values are built-in defaults and are not shown in the configuration menu.
