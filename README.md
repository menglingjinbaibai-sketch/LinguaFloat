# LinguaFloat — Windows 实时屏幕悬浮翻译助手

面向英语、日语阅读与外文软件操作场景的纯图形界面 Windows 后台常驻实时覆盖翻译软件（零黑框命令行窗口）。

---

## 一、打开与退出方式
1. **启动软件**：直接双击运行 [LinguaFloat.exe](file:///D:/Antigravity/fanyi/LinguaFloat.exe)，即打开带完整指引的**主控制面板**。
2. **随时退出（三种入口任选）**：
   - 点击主控制面板右下角红色的 **「✕ 彻底退出软件」** 按钮；
   - 点击迷你悬浮控制条右侧红色的 **「✕ 退出」** 按钮；
   - 或右键点击 Windows 右下角系统托盘里的蓝色 **「译」** 图标 → 选择 **「彻底退出 LinguaFloat」**。

---

## 二、核心功能速览
- **三向语言互译（`Alt + L` 秒切）**：支持 **「英语 → 汉语」（默认）**、**「日语 → 汉语」**、**「日语 → 英语」**。
- **双扫描模式（`Alt + R` 秒切）**：
  - **当前窗口模式（默认推荐）**：只自动识别并翻译当前激活的前台窗口（支持副屏窗口自动跟随），不干扰桌面其他区域；
  - **全局模式**：扫描并覆盖整个主屏幕（自动避开系统任务栏）。
- **原位融色覆盖 + 悬停透视原文**：译文以原背景主色调直接盖在原文位置；**鼠标移到译文上方自动变透明露出底下原文**，移开即恢复译文。
- **100% 鼠标穿透 + 动隐静显**：左键点击按钮/链接、滚轮翻页 100% 直接穿透到底层网页与软件；滚动瞬间自动隐藏旧译文，停稳后极速重翻。
- **5 大翻译渠道可切换**：Google 在线极速批量（默认免配）、MyMemory 在线（免配）、OpenAI 兼容大模型、DeepL API、本机 Ollama 模型（`qwen3.5:4b`），API Key 采用系统级 Windows DPAPI 加密保存。

---

## 三、安装与打包发布

### 1. 直接分发与安装（`release/` 目录）
- **标准安装包（推荐分发）**：[release/LinguaFloat-Setup-1.2.0-x64.exe](file:///D:/Antigravity/fanyi/release/LinguaFloat-Setup-1.2.0-x64.exe)
  - 内置完整 `.NET 9` 自包含运行环境，目标 Windows 10 (19041+) / Windows 11 64 位电脑**无需安装任何运行库**，双击即可图形化安装。
  - 支持自定义安装路径（默认 `%LOCALAPPDATA%\Programs\LinguaFloat`，免管理员弹窗）、创建桌面与开始菜单快捷方式、可选开机后台静默自启，并自动注册到 **「Windows 设置 → 应用 → 已安装的应用」** 支持一键干净卸载。
  - 支持命令行静默部署：`LinguaFloat-Setup-1.2.0-x64.exe --silent [--dir="C:\Target\Path"] [--no-shortcuts]`。
- **免安装单文件便携版**：[release/LinguaFloat-Portable-1.2.0-x64.exe](file:///D:/Antigravity/fanyi/release/LinguaFloat-Portable-1.2.0-x64.exe)（自包含单文件，拷贝即用）。

### 2. 重新一键打包构建
后续修改代码或升级 `LinguaFloat.csproj` 中的 `<Version>` 后，在项目根目录运行以下命令即可自动重新生成安装包与 SHA256 校验文件：
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\installer\build-installer.ps1
```

---

## 四、详细文档索引
- 完整功能架构与后续开发路线图：请查阅 [功能文档与开发路线.md](file:///D:/Antigravity/fanyi/%E5%8A%9F%E8%83%BD%E6%96%87%E6%A1%A3%E4%B8%8E%E5%BC%80%E5%8F%91%E8%B7%AF%E7%BA%BF.md)
- 产品需求基线文档：请查阅 [PRD.md](file:///D:/Antigravity/fanyi/PRD.md)
