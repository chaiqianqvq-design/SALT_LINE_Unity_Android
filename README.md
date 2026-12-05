当前开发分支的功能面板、模型选择和爆破玩法说明见 [Gameplay-And-Panels](Docs/Gameplay-And-Panels.md)。

# SALT LINE / 盐线 — Unity 安卓画质升级工程 v0.2

> 交付类型：**Unity LTS + URP + C# 可导入的高画质迁移源码（升级版原型）**。
> **没有 Unity Editor，因此未编译 C#、未运行场景、未构建 APK，也未通过安卓设备上的新旧画面验收。**
> 不能据此宣称“已验证最终画质比原版好”或“最终游戏已完成”。

## 这一版实际新增了什么？

该版本是在 v0.1 迁移原型上**直接修改代码和资源**，不是单纯的升级计划。

| 子系统 | v0.1 | v0.2 已写入工程 |
|---|---|---|
| 基础纹理 | 普遍限制为 1024px | 9 类贴图恢复为包内原始 UltraBase：6 类 2048px，2 类 1536px，1 类 1024px |
| PBR 表面 | WebP → 1K PNG，普通法线 | 6 套 UltraRelief 的 RGB 法线及 Alpha 高度图无损分离；URP Lit 的法线、视差、ORM 金属光滑度和 AO |
| Android 压缩 | ASTC 6×6 | ASTC **4×4**，保留真实源分辨率，不做有损“放大” |
| 纹理采样 | 默认 UV 每立面拉伸 | 世界米制 UV 重复、16× 各向异性过滤、三线性和 mipmap |
| 地图几何 | 简单立方体 | 与源碰撞 AABB 外尺寸一致的视觉倒角网格、楼顶金属压边、护角、墙肋、警示带、管线、排水盖 |
| 光照/氛围 | 基础平行光与雾 | 4096 主光阴影图、4 级阴影、软阴影、工业壁灯、一次性局部实时反射探针 |
| 后处理 | 无 | HDR、ACES、轻度 Bloom、对比度微调、轻微晕影、自动尝试创建 SSAO Renderer Feature |
| 抗锯齿 | 默认 | **4× MSAA**，原生 1.0 渲染比例（不启用降分辨率） |
| 射击反馈 | `Debug.DrawLine` | 联机客户端可见的曳光线、枪口光源、命中火花（不改变伤害判定） |

九种 Base 贴图与原始 UltraWebP 对比时，**逐像素一致**，只更换了无损图片格式。实测分辨率详情见 `Docs/Quality/QA_VISUAL_UPGRADE.json`。

**地图规则不变**：两张地图的所有 69 个战斗碰撞实体、16 个出生点、`weapons.json` 和 13 个原始 GLB 模型与 v0.1 完全相同。额外环境网格/弹道 VFX 都是**纯视觉、不提供额外碰撞/遮挡判定**。

## 在 Unity 中生成并检查

1. 在 Unity Hub 安装 Unity **6.3 LTS**（工程基线 `ProjectSettings/ProjectVersion.txt`），并安装 Android Build Support / SDK / NDK / OpenJDK。
2. 用 Unity 打开本 ZIP 的根目录（含 `Assets`、`Packages`、`ProjectSettings`），等待 Package Manager 解决 `URP 17.3`、`Netcode for GameObjects 2.5.1`、`glTFast 6.20`。
3. 点击菜单 **SALT LINE > 1. Generate URP and scene**。脚本会创建高画质 URP Renderer/Asset、Global Volume、玩家 prefab 与 `Assets/Scenes/SaltLine.unity`，并重新导入 46 个纹理。
4. 打开 `Assets/Scenes/SaltLine.unity`，先检查 Console 是否出现**编译、glTFast、URP RendererFeature**错误，再进入 Play Mode。重点核对工业管线有没有穿模、UV 重复是否合理、法线朝向、金属高光和阴影距离。
5. 在菜单使用 **SALT LINE > 3. Verify source map and weapon data** 做 Unity 侧地图与武器数值验证（离线 Python 检查结果不能替代它）。
6. 在编辑器实测通过后，运行 **SALT LINE > 2. Build Android APK** 以尝试生成 `Build/SaltLine-debug.apk`。这个文件**目前不在交付包中**。
7. 使用 Android 真机检查 GPU、显存、耗电、发热、帧时间和各视觉模块的实际观感；高保真不意味着移动 GPU 一定能承受，**不会自动降低质量掩盖问题**。

可用有许可证且安装了 Android 模块的 Unity 构建机执行：

```bash
Unity -batchmode -nographics -quit -buildTarget Android -projectPath /path/to/SALT_LINE_Unity_Android \
  -executeMethod SaltLineSetup.CiBuild -logFile /tmp/saltline-build.log
```

> 画质门槛：新旧游戏在同一地图、同视角、同分辨率下对比，**任何变暗遮挡细节、几何缺失、纹理变糊、动画退化都必须修复**。资源/配置指标达标不能直接证明所有画面的肉眼质量已经提高。

## 大厅与联机

与 v0.1 一样，保留双武器、房主权威 30 Hz 模拟、NGO UDP 直连、输入预测/插值、2–8 人对战与 45 秒重连方向逻辑。未对其通信方案作“已验证成功”的新声明。服务器只负责房间/房码/地址协调，不跑战斗逻辑。

```bash
cd Coordinator
npm test
PORT=3001 node server.mjs
```

房主 UDP 7777，服务器端口默认 HTTP 3001。手机不能用 `127.0.0.1` 指向协调机；需填写局域网 IP。无 NAT 穿透/Relay，运营商 CGNAT 下不保证直连。

## 可独立执行的验证

在工程根目录运行（需 Python 3、Pillow、numpy；Node >= 22）：

```bash
python3 Tests/verify_project.py
python3 Tests/verify_visual_upgrade.py
cd Coordinator && npm test
```

- `verify_project.py`：69 个源碰撞实体、13 GLB、双武器配置、C# 简易结构核对。
- `verify_visual_upgrade.py`：逐像素验证超高分辨率贴图与来源一致、原始模型和碰撞字节一致、渲染配置断言、弹道效果接线。
- `npm test`：HTTP 房间、容量、开局权限、恢复凭证接口。

以上**不会执行 Unity 编译/运行、验证 SSAO 可用性、检测图形质量或生成 APK**。

## 明确未完成与风险

- 本环境**没有 Unity Editor/Android SDK**，C#、URP 渲染器功能自动添加、glTFast 资源导入、场景运行均待编辑器验证和修复。
- 当前升级重点是环境材质、光照、视觉几何与枪击特效；原角色和双武器 GLB **仍是原始模型**，未进行 Blender 高模重制、补充骨骼动作或换弹动画制作。
- 原地图的准确美术布局还需与 Web 游戏参考帧逐点核对；当前 GLB 装饰物按初步近似位置放置，不等于 1:1 复刻。
- 高配固定画质可能在低端设备上过载。v0.2 **没有隐藏低质量模式**，运行时还会对不支持 ASTC / 低于质量门槛的配置发出警告；支持机型与最低 GPU/内存需实测后确定。ASTC 4×4 需要硬件/平台正确支持。
- 尚未进行 2–8 人弱网压测、角色动画验收、45 秒断线真实恢复、公网穿透、Android 真机 FPS/热测试。
- **目前没有 APK**；由 Unity Editor 构建入口生成的 APK 也必须通过真机验证才可交付为正式版。

更完整的品质门槛见 `Docs/Quality/QUALITY_GATE.md`，原有联网/服务架构见 `Docs/ARCHITECTURE.md`。

## 许可证

保留原工程 MIT LICENSE；原 `.blend` 源文件不在发行包中。请在进一步对模型二次制作或分发前核查第三方素材许可证。
