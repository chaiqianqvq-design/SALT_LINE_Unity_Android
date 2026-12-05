# 高精度地图模型

四张地图采用独立 GLB 环境模型，包含三档几何 LOD、UV、法线、切线及已有 PBR 材质。集装箱采用实体波纹板、圆角框架、门锁杆、合页及屋顶加强筋，工业设备包含法兰、螺栓与散热结构，建筑墙面包含砌块及板材接缝。

| 地图 | 模型单元 | 近景三角面 | 中景三角面 | 远景三角面 |
| --- | ---: | ---: | ---: | ---: |
| junction | 28 | 399996 | 78212 | 336 |
| tidal | 39 | 262552 | 52192 | 596 |
| dry-channel | 27 | 221376 | 16668 | 324 |
| relay-yard | 24 | 365280 | 40416 | 288 |

数量为每张地图所有单元同时使用同档模型的总量。运行时以单元的屏幕占比切换 LOD，仅加载当前地图。表格不包含地面、灯光及其他场景装饰。

## 导入与构建

`Assets/Art/HighDetailMaps` 保存经过 gzip 无损压缩的 GLB 源模型及校验清单。打开 Unity 后编辑器自动校验并解压到 `Assets/Resources/Models/Environment`，由 glTFast 导入。也可点击 `SALT LINE > 4. Import high-detail map models`。生成场景及 APK 构建入口都会准备这些资源，派生 GLB 不提交 Git。

运行时按原始地图单元安装模型并绑定 RuntimeMaterials，LOD 屏幕占比分别为 0.12、0.045、0.008。碰撞、出生点和爆破点仍由地图 JSON 定义。潮汐地图的两组窗墙保留原有开窗结构。

## 重新生成

需要 Blender 4.3 与项目现有贴图。

```bash
blender -b -t 4 --python Tools/Environment/build_high_detail_maps.py -- --map all
python3 Tests/verify_high_detail_maps.py
python3 Tests/verify_objective_maps.py
python3 Tests/verify_project.py
```

生成器直接构建几何体，不依赖外部模型。校验涵盖压缩包与原始 GLB 校验和、全部模型单元、三级 LOD、UV、法线、切线、退化三角面及正反面方向。

附带预览由 Blender 离线渲染，属于模型展示。当前环境没有 Unity Editor，Unity 编译、Android 实机帧率、光照和最终游戏画面仍需在 Unity 与设备中验收。
