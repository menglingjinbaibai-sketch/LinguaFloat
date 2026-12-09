# LinguaFloat v1.1 UI 重设计说明（交付开发用）

> **目标**：把现在“深蓝科技风 + 说明书式文字墙”的界面改成**克制、精致、有质感**的桌面工具界面，看起来像一件用心做过的作品，而不是 AI 生成的模板。
> **范围**：主控制面板 `MainDashboardWindow`、迷你悬浮条/悬浮球 `FloatingBallWindow`、设置窗口 `SettingsWindow`、历史窗口 `HistoryWindow`。托盘菜单与覆盖层 `OverlayWindow` **不改**。
> **约束**：**只改 UI 层**，`OverlayCoordinator` / 翻译 / OCR / 设置存储逻辑和所有对外事件（`RequestOpenAdvancedSettings`、`RequestMinimizeToTray`、`RefreshUiState()`、`SyncButtonLabels()` 等）的签名和行为保持不变，`App.cs` 只需改动加载主题资源这一处。

---

## 一、现状问题（对照截图）

| # | 问题 | 原因 |
|---|------|------|
| 1 | 窗口最大化后内容被横向拉满，下半屏大片空白 | 窗口可自由缩放/最大化，内容没有限制最大宽度 |
| 2 | 系统白色标题栏和深色主体割裂 | 用的是系统默认标题栏 |
| 3 | 文字又多又小，“一、二、三、四”加括号的长标题、4 条长说明像说明书 | 信息没有分层，所有内容都用同一种 12px 的权重 |
| 4 | 下拉框、复选框、文本框、滑块都是 Win 默认的白色样式 | 没有自定义控件模板 |
| 5 | 按钮和卡片没有悬停/按下反馈，显得生硬 | `CreateActionButton` 模板里没有 Trigger |
| 6 | 天蓝色大按钮、蓝色描边卡片、“✓ 已选”标签 → 很典型的 AI 模板感 | 强调色到处用，没有主次 |
| 7 | 悬浮条有 9 个文字按钮，太长太挤 | 全部用文字表示，没有图标 |

---

## 二、设计原则

1. **少即是多**：一屏只有一个主操作（开始/暂停翻译），其余都是次要操作。
2. **一种强调色，并且少用**：强调色只用在 Logo 印章和状态点上；主按钮用**象牙白底 + 黑字**，不用彩色。
3. **靠层级区分信息，不靠颜色**：用字号、字重、三级文字灰度来区分，不要到处加彩色标题。
4. **说明尽量少**：去掉“30 秒使用说明”，只留一句副标题 + 一行快捷键键帽。
5. **控件要有反馈**：所有可点的东西都要有悬停和按下状态（120ms 过渡）。
6. **窗口尺寸固定、比例紧凑**：主面板不能最大化，高度随内容自适应。

---

## 三、设计规范（Design Tokens）

### 3.1 色板（暖调墨黑）

| Token | 色值 | 用途 |
|---|---|---|
| `Bg0` | `#0D0E11` | 窗口底色 |
| `Bg1` | `#15171B` | 卡片/分组面板 |
| `Bg2` | `#1C1F24` | 次级按钮、输入框悬停、Chip |
| `Bg3` | `#252930` | 按下态、分段控件选中块 |
| `Line` | `#23262C` | 细分割线、卡片描边 |
| `LineStrong` | `#2F333A` | 输入框描边、键帽描边 |
| `Text1` | `#EDEBE6` | 主文字（暖象牙白，**不要用纯白**） |
| `Text2` | `#A3A6AD` | 次文字 |
| `Text3` | `#6B7079` | 辅助说明、占位符 |
| `Accent` | `#E2553F` | 朱砂红，**只**用于“译”字印章 Logo / 悬浮球 |
| `Ok` | `#5FC79A` | 运行中状态点 |
| `Warn` | `#E0B35A` | 警告 |
| `Err` | `#E5675A` | 网络/通道异常 |
| `Primary` | 底 `#EDEBE6` / 字 `#111214`，悬停 `#FFFFFF` | 主按钮 |

> 废弃现有的 `#0F172A / #38BDF8 / #0EA5E9` 这套 Tailwind 蓝。

### 3.2 字体

- 中文：`Microsoft YaHei UI`；英文/数字优先 `Segoe UI Variable Text`，回退 `Segoe UI`。
  FontFamily 写成：`"Segoe UI Variable Text, Microsoft YaHei UI, Segoe UI"`。
- 图标：`"Segoe Fluent Icons, Segoe MDL2 Assets"`（Win10/11 自带）。
- 窗口统一设置 `TextOptions.TextFormattingMode = Display`、`UseLayoutRounding = true`，让小字号中文更清晰。

| 层级 | 字号 | 字重 | 颜色 |
|---|---|---|---|
| 大标题 Headline | 26 | SemiBold | Text1 |
| 副标题 | 13（行高 20） | Regular | Text2 |
| 分组标签 | 11（字距 +40） | SemiBold | Text3 |
| 行标题 | 13.5 | Medium/SemiBold | Text1 |
| 行说明 | 12 | Regular | Text3 |
| 按钮文字 | 13 | SemiBold | — |
| 窗口标题栏 | 12.5 | Regular | Text2 |

### 3.3 间距与圆角

- 间距只用 4 的倍数：4 / 8 / 12 / 16 / 20 / 24 / 32。
- 圆角：输入框/按钮 8，卡片 14，分段控件外框 9、内块 7，Chip/胶囊 全圆角，印章 Logo 6。
- 阴影：只在悬浮条/悬浮球上用（`BlurRadius 18, Depth 4, Opacity 0.35`），窗口里的卡片**不加阴影**，只用 1px `Line` 描边。

### 3.4 动效

- 按钮/卡片悬停：背景色过渡 120ms。
- 开关（Toggle）滑块：位移动画 150ms，`CubicEase EaseOut`。
- 悬浮条 ↔ 悬浮球切换：Opacity + Scale 0.92→1，160ms。

---

## 四、技术实现方案

### 4.1 新增文件

```text
src/UI/Theme.xaml        # ResourceDictionary：颜色、字体、所有控件样式（编译期校验）
src/UI/ThemedWindow.cs   # 自定义深色标题栏窗口基类
```

- `Theme.xaml` 作为 WPF Page 编译（SDK 默认会包含 `**/*.xaml`），在 `App.OnStartup` 第一行、创建窗口之前加载：
  ```csharp
  Resources.MergedDictionaries.Add(new ResourceDictionary {
      Source = new Uri("pack://application:,,,/LinguaFloat;component/src/UI/Theme.xaml") });
  ```
  （路径根据实际编译后的资源路径调整。）
- 控件样式写成**隐式样式**（不带 x:Key），这样 ComboBox / TextBox / PasswordBox / Slider / ScrollBar / ToolTip 自动变成深色；按钮类样式带 Key 按需引用。

### 4.2 Theme.xaml 需要包含的样式清单

| Key | 类型 | 说明 |
|---|---|---|
| `Btn.Primary` | Button | 象牙白底黑字，高 40（主面板大按钮高 52），圆角 8；悬停变纯白，按下 Opacity 0.85，禁用 Opacity 0.4 |
| `Btn.Secondary` | Button | `Bg2` 底 + `Line` 描边 + Text1；悬停 `Bg3` |
| `Btn.Ghost` | Button | 透明底，Text2；悬停 `Bg2` 底 + Text1 |
| `Btn.Icon` | Button | 32×32 透明，图标字体 14；悬停 `Bg2` |
| `Btn.TitleBar` | Button | 46×44 标题栏按钮；悬停 `#1FFFFFFF` |
| `Btn.TitleClose` | Button | 同上，悬停 `#C42B1C` 底白字 |
| `Seg.Item` | RadioButton | 分段控件的一项：未选中 Text3、悬停 Text2；选中 `Bg3` 底 + Text1 |
| `Toggle.Switch` | CheckBox | 36×20 胶囊开关：关 = `Bg3` 轨道 + Text3 圆点；开 = `Text1` 轨道 + `Bg0` 圆点，带位移动画 |
| （隐式）ComboBox / ComboBoxItem | — | 完整模板（ToggleButton + Popup），`Bg0` 底、`LineStrong` 描边、Fluent `E70D` 下箭头；下拉层 `Bg1` + 阴影，选项悬停 `Bg2` |
| （隐式）TextBox / PasswordBox | — | `Bg0` 底、`LineStrong` 描边、圆角 8、Padding 10,7；聚焦描边变 Text3。TextBox 用 `Tag` 作为占位符（Text 为空时显示 Text3 的 Tag 文本） |
| （隐式）Slider | — | 2px 轨道 `Bg3`，已填充段 Text1，14px 圆形象牙白滑块 |
| （隐式）ScrollBar | — | 6px 细滚动条，Thumb `#33FFFFFF` 圆角，悬停加亮，无上下箭头 |
| （隐式）ToolTip | — | `Bg2` 底、`Line` 描边、圆角 6、Text1 12px |
| `Keycap` | Border 样式 | 键帽：`Bg2` 底、`LineStrong` 描边、圆角 4、Padding 5,1，字 10.5 Text2（Segoe UI） |
| `Card` | Border 样式 | `Bg1` 底、`Line` 1px 描边、圆角 14 |

### 4.3 ThemedWindow 基类（自定义标题栏）

- 用 `System.Windows.Shell.WindowChrome`：`CaptionHeight = 44`，`UseAeroCaptionButtons = false`，`GlassFrameThickness = new Thickness(0,0,0,1)`（保留 DWM 阴影），`ResizeBorderThickness` 只在可缩放窗口为 6。
- 标题栏（44px）：左侧可选 18px 朱砂印章“译” + 标题文字（12.5 Text2）；右侧“最小化 `E921`”“关闭 `E8BB`”两个按钮，必须设置 `WindowChrome.IsHitTestVisibleInChrome="True"`。
- `OnSourceInitialized` 里调用 DWM（Win11 生效，Win10 自动忽略）：
  - `DWMWA_USE_IMMERSIVE_DARK_MODE (20)` = 1
  - `DWMWA_WINDOW_CORNER_PREFERENCE (33)` = 2（圆角）
  - `DWMWA_BORDER_COLOR (34)` = `Line` 色
  - 同时统一调用原有的 `Win32Interop.ExcludeWindowFromCapture(this)`（子类里删掉重复调用）。
- 可缩放窗口最大化时给根容器加 `SystemParameters.WindowResizeBorderThickness` 的内边距，防止内容被裁掉。
- 提供 `protected UIElement Body { set; }` 放主体内容，`protected virtual void OnMinimizeClicked()` 可被重写。

---

## 五、各窗口设计

### 5.1 主控制面板 `MainDashboardWindow`

**窗口**：宽 **560**，`SizeToContent = Height`，`ResizeMode = CanMinimize`（**不能最大化**），居中启动。继承 `ThemedWindow`，标题栏显示印章 + “LinguaFloat”。
**标题栏行为**：“—” 触发 `RequestMinimizeToTray`（提示“收起到后台”），“✕” 调用 `Close()`（沿用 App 里现有的 Closing 逻辑）。

**布局（左右边距 32）**：

```text
┌──────────────────────────────────────────────────┐
│ [译] LinguaFloat                          —   ✕  │ 44px 标题栏
├──────────────────────────────────────────────────┤
│  ● 待命                                          │ 状态胶囊
│                                                  │
│  让英文，在原处成为中文。                         │ Headline 26
│  译文贴合原文位置显示，不挡点击；悬停即可看回原文。│ 副标题 13 Text2
│                                                  │
│  ┌────────────────────────────────────────────┐  │
│  │  ▶  开始翻译                     [Alt] [Q] │  │ 主按钮 52px
│  └────────────────────────────────────────────┘  │
│                                                  │
│  偏好                                            │ 分组标签
│  ┌────────────────────────────────────────────┐  │
│  │ 语言              [英→中 | 日→中 | 日→英]   │  │
│  │──────────────────────────────────────────── │  │
│  │ 范围              [当前窗口 | 整个屏幕]     │  │
│  │ 仅翻译正在使用的窗口                        │  │ 行说明（随选项变化）
│  │──────────────────────────────────────────── │  │
│  │ 翻译引擎          [Google 翻译        ▾] ⚙ │  │
│  │──────────────────────────────────────────── │  │
│  │ 开始后收起面板                        (●—) │  │ Toggle
│  └────────────────────────────────────────────┘  │
│                                                  │
│  [Alt][Q] 开关  [Alt][L] 语言  [Alt][R] 范围  [Alt][S] 重扫 │ 键帽行，Text3
├──────────────────────────────────────────────────┤
│ 实时状态文字（Text3，超长省略）  历史记录  高级设置  退出 │ 底栏，Ghost 按钮
└──────────────────────────────────────────────────┘
```

**细节**：

- **状态胶囊**：圆角全圆，Padding 10,4，11.5px。
  - 待命：`●` Text3 + “待命”
  - 运行：`●` Ok 色 + “正在翻译 · 英 → 中”
  - 异常：`●` Err 色 + “通道异常”，底栏状态文字也变成 Err 色
- **Headline 跟着语言方向变**：英→中“让英文，在原处成为中文。”；日→中“让日文，在原处成为中文。”；日→英“让日文，在原处成为英文。”
- **主按钮**：左边是图标（Fluent `E768` 播放 / `E769` 暂停）+ 文字“开始翻译 / 暂停翻译”，右边放两个键帽 `Alt` `Q`（主按钮上的键帽用 `#14000000` 底 + `#33000000` 描边，适配白底）。运行中的时候按钮改成 `Btn.Secondary` 样式，文字左边加一个 Ok 色圆点，表示“正在运行，点击暂停”。
- **语言 / 范围**：用 `Seg.Item` RadioButton 做分段控件，外框是 `Bg0` 底 + Padding 3 + 圆角 9。程序里设置 `IsChecked` 的时候要加防重入标记，避免重复触发 Checked 事件。
- **范围的行说明**：当前窗口 →“仅翻译正在使用的窗口”；整个屏幕 →“扫描整个主屏幕，自动避开任务栏”。
- **翻译引擎下拉框文字精简**：`Google 翻译` / `MyMemory` / `OpenAI 兼容` / `DeepL` / `Ollama 本地`；右侧 ⚙（`E713`）图标按钮触发 `RequestOpenAdvancedSettings`。
- **卡片行**：每行高约 56，Padding 18,14；行之间用 1px `Line` 分割线（左右缩进 18）。
- **去掉**：“一、二、三、四”编号标题、“✓ 已选/选择”标签、整块“30 秒快速使用说明”、红色大“彻底退出软件”按钮（改成底栏的 Ghost“退出”，悬停时文字变 Err 色）。
- 保留所有公共事件和 `RefreshUiState()`，`_autoMinimizeCheck` 改成 Toggle，默认开启。

### 5.2 迷你悬浮条 / 悬浮球 `FloatingBallWindow`

**展开态：胶囊控制条**（高 40，圆角 20，底色 `#F214161A`，`Line` 描边，加阴影）：

```text
( ● 识别中…  │  (▶)  [英→中] [窗口]  ↻  │  ⌂  ⏱  ⚙  ⌄  ✕ )
```

| 元素 | 实现 |
|---|---|
| 状态点 + 状态文字 | 7px 圆点；文字 11.5 Text2，`MaxWidth 150`，超长省略，完整内容放 ToolTip |
| 分隔线 | 1×16，`Line` |
| 运行/暂停 | 28px 圆形，象牙白底 + 黑色图标（`E768`/`E769`） |
| 语言 Chip | 高 26 全圆角，`Bg2` 底，Text1 12px，点击切换语言 |
| 范围 Chip | 显示“窗口 / 全屏”，点击切换 |
| 重扫 | `Btn.Icon` `E72C` |
| 主面板 / 历史 / 设置 | `Btn.Icon`：`E80F` / `E81C` / `E713` |
| 收起 | `Btn.Icon` `E70D` |
| 退出 | `Btn.Icon` `E8BB`，悬停变 Err 色 |

- 所有按钮都要有 ToolTip（写上快捷键，例如“暂停 (Alt+Q)”），并保持 `Focusable = false`。
- 空白区域按住可拖动窗口（保留现有 DragMove 逻辑）。
- 总宽度控制在约 **480px** 以内（现在大约 640px）。

**收起态：悬浮球** 40×40，圆角 12（印章造型，**不要正圆**），`Accent` 朱砂红底，白色“译”字 17 Bold；右下角放一个 9px 状态点，外面套 2px `Bg0` 描边圈。悬停时 Scale 1.06。保留现有的“点击展开 / 拖动不展开”判断逻辑。

### 5.3 设置窗口 `SettingsWindow`

**窗口**：宽 **520**，`SizeToContent = Height`，不可缩放，继承 `ThemedWindow`，标题“设置”。保留 `Topmost`。

```text
常规
┌ Card ───────────────────────────────────────┐
│ 语言        [英→中 | 日→中 | 日→英]         │
│ 范围        [当前窗口 | 整个屏幕]           │
│ 翻译引擎    [OpenAI 兼容             ▾]     │
│ 停稳延迟    ━━━━━●━━━━━━━   250 ms          │
│ 滚动停止后多久开始识别                      │
└─────────────────────────────────────────────┘

OpenAI 兼容                         ← 分组标题跟随所选引擎变化
┌ Card ───────────────────────────────────────┐
│ 接口地址                                    │
│ [https://api.deepseek.com/v1             ]  │
│ 模型                                        │
│ [deepseek-chat                           ]  │
│ API 密钥                       🔒 本机加密   │
│ [••••••••••••                            ]  │
└─────────────────────────────────────────────┘
状态提示行（测试结果 / 错误，带颜色）

[清空缓存]                     [测试连接] [保存]
```

- **只显示当前所选引擎的配置区**（切换引擎时同步切换）：
  - Google / MyMemory：一行 Text3 文字“无需配置，开箱即用。”
  - OpenAI 兼容：接口地址 / 模型 / API 密钥
  - DeepL：接口地址 / API 密钥
  - Ollama：服务地址 / 模型（可编辑下拉框）+ `Btn.Secondary`“检测本机模型”
- 输入框的标签放在输入框**上方**（12px Text2，与输入框间距 6），字段之间间距 14。
- 语言、范围改用分段控件；`ApplyToSettings` 里改成从 RadioButton 读取选中项，**写入的字段和枚举值不变**。
- 底部按钮：左边 `Btn.Ghost`“清空缓存”，右边 `Btn.Secondary`“测试连接” + `Btn.Primary`“保存”。
- 状态提示行颜色：进行中 Text2 / 成功 Ok / 警告 Warn / 失败 Err。默认显示快捷键提示的那行文字删掉。

### 5.4 历史窗口 `HistoryWindow`

**窗口**：560×600，可缩放（最小 440×400），继承 `ThemedWindow`，标题“翻译历史”。

```text
[ 🔍  搜索原文或译文…                  ]  清空
───────────────────────────────────────────
11:46:02 · 英→汉 · Google                  ← 11px Text3
Global Permissions and Settings            ← 13px Text2
全局权限和设置                              ← 14px Text1
───────────────────────────────────────────
...
```

- 搜索框：左侧放 `E721` 放大镜图标，占位符“搜索原文或译文…”；“清空”用 `Btn.Ghost`。
- 列表**不要用卡片堆叠**，改成用 1px `Line` 分割的条目，每条 Padding 16,12，悬停 `Bg1` 底。
- 点击整条复制原文+译文，复制后这条的元信息行临时变成 Ok 色“✓ 已复制”，1.2 秒后恢复。
- 空状态：居中显示两行，“还没有翻译记录”（14 Text2）和“开始翻译后，识别到的文字会出现在这里。”（12 Text3）。
- 列表数据多的时候改用 `ItemsControl` + `VirtualizingStackPanel`（250 条以内也可以先不做）。

---

## 六、文案规范

- 句子要短，不要堆砌技术词（“100% 硬件级穿透”“双极性”之类只写在文档里，不出现在界面上）。
- 用“中”代替界面里的“汉”：`英 → 中`、`日 → 中`、`日 → 英`（`AppModels.GetLanguagePairMeta` 的 ShortLabel / FullLabel 可以一起改，历史记录里的旧标签保持原样即可）。
- 按钮用动词：开始翻译 / 暂停翻译 / 保存 / 测试连接 / 退出。
- 托盘气泡文案顺便精简为：标题“LinguaFloat 在后台运行”，内容“双击托盘图标可重新打开面板”。

---

## 七、验收标准

1. 四个窗口都没有任何系统白色控件（标题栏、下拉框、输入框、滑块、滚动条、提示框）。
2. 主面板不能最大化；在 100% / 125% / 150% DPI 下，主面板不需要滚动就能完整显示，高度不超过 680 逻辑像素。
3. 所有可点击元素都有悬停态和按下态。
4. 主面板第一眼只看到一个主按钮；界面上的强调色只出现在印章 Logo 和状态点。
5. 悬浮条宽度 ≤ 480px，悬浮球为 40px 朱砂印章造型。
6. 功能回归：开始/暂停、Alt+Q/L/R/S、语言与范围在主面板/悬浮条/托盘三处保持同步、设置保存后生效、测试连接、检测 Ollama、历史搜索与复制、收起到托盘、退出，全部和 v1.0 表现一致。
7. 所有窗口仍然被排除在截图之外（`WDA_EXCLUDEFROMCAPTURE`），不会被 OCR 识别到自己。
8. 编译 `dotnet build -c Release` 零警告新增；`--selftest` 仍然通过。

> **建议**：调试时可以加一个 `--uisnapshot <目录>` 启动参数，用 `RenderTargetBitmap` 把四个窗口渲染成 PNG 方便检查效果——因为这些窗口开启了截图排除，普通截图工具截不到。
