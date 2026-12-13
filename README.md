# 维途 · Hyperway

从卧室书架后的暗门出发，沿着高维回廊走进北京永定门、轨道栖居站和听潮庭。你可以在十八个时刻之间切换，改变重力，带着手里的物件穿越时间。

[官方网站](https://hyperway-team.github.io/) · [下载 Windows x64 版](https://github.com/Hyperway-Team/hyperway/releases/latest) · [操作指南](packaging/windows/Play.txt)

## 游玩

从 Releases 下载安装程序和同版 SHA256SUMS.txt。安装后启动「维途」，按 F1 查看探索手册。游戏支持离线游玩，键鼠与摄像头手势均可操作。

## 源码

- [游戏逻辑](unity/Assets/Hyperway/Runtime) 包含场景、时间、重力、交互与存档实现。
- [手势输入](gesture) 使用 Python 3.11 和 MediaPipe。模型来源与校验值见[模型声明](packaging/windows/Model-Notice.txt)。
- [工程脚本](scripts) 用于生成资源、检查依赖、构建游戏和制作安装包。

在仓库根目录使用 Python 3.11 运行以下命令，可检查输入协议和资源清单。

~~~sh
python -m unittest discover -s tests
python scripts/asset_packages.py validate-manifest
~~~

游戏工程使用团结引擎 1.11.0，打开目录为 unity。完整版场景依赖外置模型、材质和贴图，源码仓库保留资源引用，未包含完整美术资源包。仅克隆仓库无法重建完整游戏。体验全部场景请下载 Windows 安装包。

## 许可

Hyperway Team 自有程序源码及脚本采用 [MIT 许可](LICENSE)。美术、音乐、品牌标识和安装包不在该授权范围内。第三方软件、模型和素材沿用各自许可，详见[素材署名](packaging/windows/Interior-Asset-Credits.txt)、[依赖来源](packaging/windows/Dependency-Sources.txt)及安装目录内的声明。
