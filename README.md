# GTX CUDA Guard for Blender Cycles

**Blender 5.2 崩溃？GTX 1080 渲染报 CUDA 错误？粒子一渲染就闪退？** 如果你在搜 **“Blender 5.2 崩溃”“GTX 1080 CUDA 报错”“GTX 10 系老显卡渲染闪退”“粒子渲染闪退”“Illegal address 解决方法”**，很可能就是这里说的兼容问题。下面是我们在 GTX 1080 + Blender 5.2.0 LTS 上实测通过的**粒子实例兼容修正**：不降采样、不换渲染器，**312 采样**重新跑通。

> 报错原文 / 同义词：`Illegal address in CUDA queue copy_from_device` · `CUDA error 700: an illegal memory access was encountered` · `Illegal address in cuStreamCreate(...)` · Windows 事件 `Graphics SM Warp Exception ... Out Of Range Address` · Cycles CUDA 地址错误 · 渲染中途闪退 · GTX 10xx / Pascal 老显卡。<br>
> 适用范围：**Blender 5.2 LTS · Cycles · CUDA · GTX 10 系 / Pascal**。仅 GTX 1080 8GB / 驱动 582.78 / Windows 实测；GTX 1060、GTX 1070、GTX 1080 Ti 等同样报错的 GTX 系列显卡可以先试这个 workaround，但不保证。<br>
> English search terms: *Blender 5.2 crash · GTX 1080 CUDA error · CUDA illegal address · cycles particle render crash · CUDA error 700 workaround*.

[![License: GPL-3.0-or-later](https://img.shields.io/badge/License-GPL--3.0--or--later-blue.svg)](LICENSE)

## 这是什么

Blender 5.2（Cycles / CUDA，GTX 1080）在渲染一个 1920×1080 的复杂场景时，会在采样进行到约 30 秒到 3 分钟时随机崩溃：

```
Illegal address in CUDA queue copy_from_device
(integrator_shade_surface integrator_sorted_paths_array prefix_sum)
```

Windows 系统日志对应 `nvlddmkm` 事件 13：`Graphics SM Warp Exception ... Out Of Range Address`。
崩溃后同一个 Blender 进程再点渲染会立刻报 `Illegal address in cuStreamCreate(... queue.cpp:21)`——那是 CUDA 上下文已经“中毒”（sticky error），**重启 Blender 即可**，不是新 bug。

隔离测试后，触发条件锁定到了 **Collection 粒子实例化**：只要场景里存在
`render_type = 'COLLECTION'` 且 `use_collection_pick_random = False` 的粒子系统，这个场景的 GPU 渲染就会在长时间采样中越界。**只把 `use_collection_pick_random` 拨到 `True`**，同样的 312 采样就能稳定渲完，彩色粒子环也保留。

本项目提供：

- **GTX CUDA Guard 插件**：一键把上述开关应用到所有 Collection 粒子系统，并恢复你原来的采样设置（312 / 自适应）。带 Undo。
- **旧 fallback**：64 采样 + 关闭自适应采样的安全预设（之前没找到触发点时的方案）。
- **Windows 一键安装器**（含源码）：自动检测 Blender 5.2、安装并启用插件。
- **无界面脚本**：`gtx_safe_render.py` 可在命令行直接渲染。
- **技术笔记**：`TECHNICAL_NOTES.md` 记录了完整的隔离实验与已知限制。

> ⚠️ 这是基于场景数据和实验得到的**兼容规避方案**（workaround），不是合入 Blender 上游的源码补丁，也不是 NVIDIA 官方方案。只在一个具体机器/场景上做过实测，请先备份 `.blend`。

## 实测结果（GTX 1080 8 GB · 驱动 582.78 · Blender 5.2.0 LTS · CUDA）

| 配置 | 结果 | 耗时 |
|---|---|---|
| 原始 312 采样 + 自适应 + 1920×1080 + OIDN | ❌ 多次崩 | 0:24–2:58 |
| 隐藏 `环体` 粒子系统，其余不动（312 + 自适应） | ✅ 通过 | 179.85 s |
| 粒子改成 OBJECT 实例（仍 40,000 粒子） | ✅ 通过，但粒子环变单色红 | 255.28 s |
| **仅 `use_collection_pick_random=True`**（312 + 自适应） | ✅ **2/2 通过，混色粒子环保留** | **259.84 s / 264.72 s** |
| 旧 fallback：64 采样 + 关自适应 | ✅ 2/2 通过 | 104.98 s / 106.44 s |

**速度对比 CPU**：25% 分辨率、8 采样的 GPU 渲染实测 2.99 s（CPU 4.78 s）；线性外推 CPU 全图 312 采样约 **50 分钟**，GPU 兼容修正实测 **约 4.4 分钟** → **约 11× 快于 CPU**（估算值，不是完整 CPU 全图实测）。

## 下载与安装

前往 **[Releases](https://github.com/wenshuijun/-Blender-GTX-CUDA-/releases/latest)** 下载 `GTX_CUDA_Guard_v1.1.0_win64.zip`（Windows x64，约 3 MB，不含大块日志）。

1. 先保存并关闭 Blender。
2. 解压 zip，双击 `GTX_CUDA_Guard_一键安装.exe`。
   - 它会自动检测 `blender.exe`（例如 `Blender 5.2.0 LTS`）。
   - 点「一键安装 GTX CUDA Guard」：安装器把内嵌插件源码交给 Blender，由 Blender 自己写入用户 addons 目录、启用插件并保存偏好设置（原 `userpref.blend` 自动备份）。
   - 如果 Blender 正在运行，安装器会提示你保存并关闭，不会强行关闭它。
3. 重新打开 Blender，打开你的场景 → **渲染属性** → 最下面展开 **GTX CUDA Guard** → 点
   **Apply particle compatibility fix (keep full samples)**。
   - 插件会把所有 `COLLECTION` 类型粒子系统的 `use_collection_pick_random` 置为 `True`；
   - 如果你之前应用过 64 采样安全预设，它会自动从场景快照恢复 **samples=312、自适应采样开**。
4. 按 **F12**。
5. 想撤销：点 **Undo particle compatibility fix**；想退回 64 采样：点 **Apply GTX safe sampling preset**。

> 安装器是未签名的 Windows exe（.NET Framework WinForms，源码在 `installer_Program.cs`，可自行用 `build_installer.ps1` 编译）。SmartScreen 可能提示「更多信息 → 仍要运行」。
> 没有管理员权限也能安装：只操作当前用户的 Blender 配置目录。

## 手动做同样的修正（不装插件）

1. 选中发射粒子的物体（本场景是 `环体`）→ 粒子属性 → 渲染 → 渲染为 `集合(Collection)` → 勾选 **Pick Random / 随机挑选**。
2. 或者执行这段 Python（Blender 的 Scripting 或 `--python-expr`）：

```python
import bpy

for ob in bpy.context.scene.objects:
    for ps in getattr(ob, "particle_systems", []):
        st = ps.settings
        if (st.render_type == "COLLECTION"
                and st.instance_collection is not None
                and not st.use_collection_pick_random):
            st.use_collection_pick_random = True
```

改完可以直接 F12（原来的 312 采样/自适应设置不变）。
注意：这等价于插件里的按钮；只是对“Collection 粒子非 Pick Random 模式”的规避，不会修复其他原因导致的 CUDA 错误。

## 命令行安全渲染

```powershell
& "<Blender 安装目录>\blender.exe" -b "path\to\scene.blend" -P "gtx_safe_render.py" -- `
  --out "out.png" --samples 312 --adaptive 1 --particle-compat 1
```

- `--particle-compat 1`：启用本项目的 Collection 粒子兼容开关
- `--samples 312 --adaptive 1`：还原原始采样设置（默认 64 是 fallback）
- 不加 `--particle-compat` 时就是旧 64 采样安全渲染（约 105 秒）

## 仓库文件

| 文件 | 说明 |
|---|---|
| [`gtx_cuda_guard.py`](gtx_cuda_guard.py) | Blender 插件 v1.1（GTX CUDA Guard：粒子兼容修正 + Undo + 64 采样 fallback） |
| [`gtx_safe_render.py`](gtx_safe_render.py) | 无界面渲染脚本，支持 `--particle-compat` / `--samples` / `--adaptive` |
| [`installer_Program.cs`](installer_Program.cs) | Windows 一键安装器 C# WinForms 源码（内嵌 `gtx_cuda_guard.py`） |
| [`build_installer.ps1`](build_installer.ps1) | 用 Windows 自带 csc 重新编译安装器 |
| [`example_312s.png`](example_312s.png) | 312 采样 + 粒子兼容修正后的 1920×1080 成图 |
| [`TECHNICAL_NOTES.md`](TECHNICAL_NOTES.md) | 详细诊断：报错解释、隔离实验、假设与限制 |
| [`CHANGELOG.md`](CHANGELOG.md) | v1.0 → v1.1 变更 |
| [`LICENSE`](LICENSE) | GPL-3.0-or-later 全文 |

重新编译：`powershell -ExecutionPolicy Bypass -File build_installer.ps1`（Windows 默认执行策略禁止直接运行未签名 ps1 时用这个写法）。

## 限制与注意事项

- **只在以下环境实测**：Windows 11 / GTX 1080 8 GB / NVIDIA 582.78 / Blender 5.2.0 LTS / CUDA；单帧 1920×1080 / 312 采样 / 自适应 / OIDN。其他场景、显卡、版本可能表现不同。
- **单帧通过 2/2**；动画序列未验证。长动画建议先小范围试渲染。
- 触发条件锁定不等于已经找到 Cycles 源码里的那一条越界指令（没有 compute-sanitizer 源码级证据）。如果以后 Blender 上游修复，应优先用上游修复。
- 插件/安装器只改内存里的设置或不自动保存 .blend；请先另存副本。
- 别再在同一 Blender 进程里反复重试崩溃后的渲染：`cuStreamCreate` 错误只能靠重启 Blender 消除。
- 原始测试日志含本机路径/用户名，未上传到本仓库。

## 许可

GPL-3.0-or-later。见 [`LICENSE`](LICENSE)。与 Blender Foundation、NVIDIA 无隶属关系。
