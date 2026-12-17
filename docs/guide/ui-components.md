# 公共 UI 组件库与界面开发规范

本指南是项目移动端 UI 开发的统一组件手册。**新建页面、弹窗、菜单或改造现有界面时，请优先选用本库中的公共组件**，避免在业务页面中自行拼接原版贴图、重复绘制边框投影或维护多套按钮皮肤。

- 全部核心控件位于 `Assets/LovePlusDemo/Scripts/`，均基于 Unity UGUI 构建，并原生适配**全局字体切换**与**高清素材开关**。
- 开发环境、构建流程与调试模式入口请参阅 [开发者指南](developer-guide.md)。

> **游戏内实时预览**：开启调试模式后，在 **标题页「设置 → 调试菜单 → UI 组件」** 或 **实时房间「设置 → 调试菜单 → UI 组件」** 中，可交互式查看七大类组件的常态、按压、选中、禁用与高清切换效果：**普通按钮**、**纹理按钮**、**异形按钮**、**选项菜单**、**窗口面板**、**加载动画**、**标题栏**。

---

## 快速选型索引

| 使用场景 | 推荐组件 / 入口 | 跳转 |
| --- | --- | --- |
| 页面顶部标题栏 | `LovePlusTitleBar.Create` | [标题栏](#21-标题栏-loveplustitlebar) |
| 无框左右翻页箭头 | `LovePlusChevronButton.Create` | [无框翻页箭头](#22-无框翻页箭头-lovepluschevronbutton) |
| 白底灰边确认 / 取消按钮 | `LovePlusStandardButton.Create` | [普通文字按钮](#31-普通文字按钮-loveplusstandardbutton) |
| 方形带纹样短文字按钮 | `LovePlusTexturedButton.Create` | [小圆角纹理按钮](#32-小圆角纹理按钮-loveplustexturedbuttoncreate) |
| 底部左右角「确定 / 返回」弧线按钮 | `LovePlusTexturedButton.CreateArced` | [单侧弧线按钮](#33-单侧弧线按钮-loveplustexturedbuttoncreatearced) |
| 列表菜单 / 房间菜单 / 邮件 / 数据条 | `LovePlusOptionMenuItem.Create*` | [选项菜单行](#41-独立选项菜单行-loveplusoptionmenuitemcreate--createlplus) |
| 带圆形图标槽的主菜单 / 电话 / 快捷项 | `LovePlusIconMenuItem.Create*` | [图标菜单行](#46-圆环图标菜单行-loveplusiconmenuitemcreate) |
| 剧情对话分支 / 带编号选项 | `LovePlusChoiceButton.Create` | [通用编号选择框](#49-通用编号选择框-lovepluschoicebutton) |
| 列表容器 / 弹窗底板 / 滚动窗口 | `LovePlusWindowFrame.Create` | [窗口底板（11 种样式）](#51-窗口底板-lovepluswindowframecreate) |
| 带固定标题栏的滚动对话窗 | `LovePlusWindowFrame.CreateTelephoneDialog` | [电话对话框](#52-带固定标题的电话对话框-lovepluswindowframecreatetelephonedialog) |
| 提示 / 确认 / 加载模态对话框 | `LovePlusInformationDialog.Create` | [信息对话框](#53-通用信息对话框-loveplusinformationdialogcreate) |
| 整屏白屏 / 黑屏页面切换过渡 | `LovePlusScreenTransition.ForCanvas` | [整屏过渡](#61-整屏白屏--黑屏过渡-loveplusscreentransition) |
| 局部圆点转圈 / 全局读档加载页 | `LovePlusLoadingSpinner` / `LovePlusStartupSequenceController` | [加载指示](#62-圆点加载动画-loveplusloadingspinnercreate) |

---

## 一、构建 UI 的通用约定

1. **坐标与安全区边界**：
   - 组件的 `position` 与 `size` 均采用父级 Canvas 逻辑单位。
   - **整屏宿主 vs 安全区**：顶部标题栏（如「选项」「声音显示」）与底部贴角弧线按钮（如个人信息页「取消 / 确定」）可直接挂在整屏宿主下避免留白；正文列表与常规交互区应放在安全区容器内。
   - **浮层层级**：需要在 HUD 之上拦截输入的全屏安全区页面，使用 [`LovePlusUiOverlayLayer.Apply`](../../Assets/LovePlusDemo/Scripts/LovePlusUiOverlayLayer.cs) 提升 Canvas 排序与 `GraphicRaycaster` 优先级。
   - **折叠屏画布**：页面弹窗、遮罩、全页特效和拖动比例使用 `LovePlusSafeArea.ContentCanvasFor` 获取游戏画布。鸿蒙的设备根画布还包括留白，不能用它的宽高定位游戏元素。全屏转场统一通过 `LovePlusScreenTransition.ForCanvas` 创建，通过 `ExistingForCanvas` 查询，避免嵌套画布分别创建遮罩。
2. **字体与高清映射**：
   - 公开按钮与菜单项均通过 `Label` 暴露 `UnityEngine.UI.Text` 并自动通过 `LovePlusFontBinding` 绑定全局界面字体（`LovePlusFontRole.Interface`）或剧情字体（`LovePlusFontRole.Story`）。
   - 修改单个实例的 `Label.fontSize` 仅影响该实例；全局字体刷新只替换 `Text.font`，不会重置字号。
   - 使用贴图的控件统一基于 `LovePlusHighDefinitionUiImage` / `LovePlusHighDefinitionUiRawImage`，自动跟随「高清素材」设置并在缺图时无缝回退原图。
3. **热区与视觉分离**：
   - 按钮和菜单项在按住时仅偏移视觉子节点（通常向右下移动 `(2, -2)` 或 `(1, -1)` 逻辑单位），**根节点与点击命中区始终固定**，松开、禁用或隐藏后自动复位。
4. **职责边界**：
   - 组件只负责视觉呈现、交互反馈与基础滚动/裁切；**业务状态、音效播放、输入票据（ticket）防重入与存档写入一律由宿主管理**。

---

## 二、标题栏与导航控件

### 2.1 标题栏 `LovePlusTitleBar`

![标题栏的图集与自定义实时文字](assets/ui-components/title-bar.png)

从原版图集提取并接入 8 倍高清无字底板的通用页面标题栏。支持实时文字标题（跟随全局界面字体），也保留原贴图题字兼容入口。

```csharp
// 推荐：实时文字标题（随全局字体切换，可随时修改文案）
var titleBar = LovePlusTitleBar.Create(page, uiFont, "Page Title", "物品列表");
titleBar.Label.text = "商品详情";

// 按需关闭原阴影并改用轻薄物理像素阴影（例如 L+ 页面使用 2px）
titleBar.ShowShadow = false;
titleBar.ThinShadowPixels = 2;

// 兼容入口：原版题字贴图（新页面不推荐使用）
var legacyTitle = LovePlusTitleBar.CreateWithTexture(
    page, "Gallery Title", "LovePlusDemo/UI/Gallery/Com_M_Sel_Plate_Text02_00_00");
```

**布局与属性要点**：
- **画幅与锚点**：根节点 `240 × 28`（`ReferenceSize`），默认锚定父级顶部中央并下移 `13` 逻辑单位（可通过 `topInset` 调整）；底板为 `252 × 39`（左右各超出 6 单位，与原版一致）。
- **阴影控制**：`ShowShadow` 默认 `true`；设为 `false` 时仅截取 `240 × 27` 白面板 UV，不加载额外贴图。关闭原阴影时可设置 `ThinShadowPixels`（默认 `0`），按实际屏幕物理像素绘制贴合白面板下沿的浅灰渐淡阴影（开启原阴影时自动隐藏，不叠加）。
- **实时文字**：位于 `(0, 0)` 的 `180 × 27` 居中区域，默认 `12` 号（`DefaultFontSize`）、深灰 `#323434`（`TitleColor`），长标题自动在 `8–12` 号间适配，`alignByGeometry = true`，图文均不拦截触摸。
- **高清底板**：内置高清底板 `LovePlusDemo/UI/TitleBarRedraw/Com_M_Sel_Plate_V_Base`（`2016 × 312` RGBA32 无压缩），原 `252 × 39` 纹理作为回退；可用 `python3 -m tools.LovePlusTitleBarArt --check` 校验资源完整性。

<details>
<summary>展开查看：底板与 9 张原版图集题字资源对照表（供兼容与考据）</summary>

| PNG 文件名（前缀 `LovePlusDemo/UI/Gallery/`） | 尺寸 | 用途 / 原题字语义 |
| --- | --- | --- |
| `Com_M_Sel_Plate_V_Base.png` | `252 × 39` | 白底、加号、心形与下缘阴影底板（正式标题唯一依赖的原图） |
| `Com_M_Sel_Plate_Text02_00_00.png` | `144 × 28` | 图集首页 / 「画廊」 |
| `Com_M_Sel_Plate_Text02_01_00.png` | `144 × 28` | 事件画廊 |
| `Com_M_Sel_Plate_Text02_01_01.png` | `144 × 28` | 回忆画廊 / 「告白前的回忆」 |
| `Com_M_Sel_Plate_Text02_01_02.png` | `144 × 28` | 梦境之后的画廊 / 「梦境之后」 |
| `Com_M_Sel_Plate_Text02_01_04.png` | `144 × 28` | 迷你剧画廊 / 「青春的第1页」 |
| `Com_M_Sel_Plate_Text02_02_00.png` | `144 × 28` | 插画画廊 |
| `Com_M_Sel_Plate_Text02_02_01.png` | `144 × 28` | 梦境画廊 / 「梦境的回忆」 |
| `Com_M_Sel_Plate_Text02_02_02.png` | `144 × 28` | 特别画廊 |
| `Com_M_Sel_Plate_Text02_02_02_00.png` | `144 × 28` | 幻灯片播放 |

</details>

### 2.2 无框翻页箭头 `LovePlusChevronButton`

适用于商店翻页等需要纯箭头、不带白底或边框的轻量级导航按钮：

```csharp
var next = LovePlusChevronButton.Create(parent, "Next Page", new Vector2(105, 0), right: true, GoNext);
```

- 保留 `26 × 24` 透明命中区与标准 Unity `Button` 的按压/禁用状态；翻页逻辑与输入保护由宿主负责。

---

## 三、按钮组件

### 3.1 普通文字按钮 `LovePlusStandardButton`

![普通按钮的普通、按压和不同尺寸样例](assets/ui-components/standard-button.png)

适用于弹窗与通用页面中的白底灰边文字操作（如「是」「否」「确认」「继续」），样式对齐原版 `SysPopup`（`C_Com_Win_Btn_YesL_Off` / `Press`）。

```csharp
var confirm = LovePlusStandardButton.Create(
    parent, uiFont, "Confirm Button", "确认选择",
    new Vector2(0, -60), new Vector2(120, 37), ConfirmSelection);

confirm.Label.text = "继续";
confirm.interactable = canConfirm;
```

- **尺寸拉伸**：基准尺寸 `94 × 37`，左右两端各保留 `10` 逻辑单位圆角，横向仅拉伸中段，纵向按目标高度缩放。
- **字号**：默认 `16` 号并开启 Best Fit（`8–16` 号自动适配）。
- **交互反馈**：按住时切换青色按压皮肤并将底板与文字整体向右下偏移 `(2, -2)`，点击热区保持不动；禁用时自动变淡并屏蔽输入。
- **高清皮肤**：内置 `StandardButtonNormal` / `StandardButtonPressed` 基础图（`94 × 37`）与高清图（`564 × 222`），随 APK 携带并遵循高清素材开关。

### 3.2 小圆角纹理按钮 `LovePlusTexturedButton.Create`

![小圆角纹理按钮的紧凑、宽松、两行文字和选中样例](assets/ui-components/textured-button.png)

适用于方形短文字按钮（如「确定」「关闭照片」或两行短标签），参考原版 `Com_btn_k01_b` / `k01_bON` / `op02_b`。

```csharp
var photos = LovePlusTexturedButton.Create(
    parent, uiFont, "Close Photos", "关闭\n照片",
    new Vector2(0, -50), new Vector2(44, 42), ClosePhotos,
    padding: new RectOffset(2, 2, 1, 1), fontSize: 12);

photos.Selected = isSelected;
```

- **边框与高亮色**：常态 `#D0D0D0`，按住 / 焦点 / `Selected = true` 时切换为公开高亮色 `LovePlusTexturedButton.HighlightBorderColor`（`#77FFFF`）；其他页面（如数据管理存档闪烁框）也可直接复用该常量。
- **纹理填充**：创建时默认从 `C_Com_Btn_Efe02` / `C_Com_Btn_Efe04` 随机抽取并随机截取横向位置（可传 `patternResource` 显式指定，或设 `showPattern: false` 关闭），按压与松开复用同一段裁切。
- **排版**：默认字号 `13`、默认内边距 `左右 3 / 上下 2`；支持 `\n` 与自动换行，文字按字形居中并允许纵向略微超出 padding 框，防止紧凑按钮截断字形。

### 3.3 单侧弧线按钮 `LovePlusTexturedButton.CreateArced`

![左弧和右弧按钮的未选中与选中状态](assets/ui-components/arced-button.png)

按原版 `C_Com_icon_k`（左弧「确定」）与 `C_Com_icon_m`（右弧「返回」）的 `82 × 32` 比例绘制，底边与直侧保持开放样式，专用于页面底部左右两角的主操作按钮。

```csharp
var confirm = LovePlusTexturedButton.CreateArced(
    parent, uiFont, "Confirm", "确定",
    new Vector2(-56, -100), arcOnRight: false, onClick: Confirm, height: 40);

var back = LovePlusTexturedButton.CreateArced(
    parent, uiFont, "Back", "返回",
    new Vector2(56, -100), arcOnRight: true, onClick: GoBack, height: 40);
```

- **等比缩放**：仅需传入 `height`，宽度、弧线半径与字号（`round(14 × height / 32)`）均自动等比联动。
- **文案限制**：建议 `1–4` 字单行短文案，文字自动向直侧微偏居中；内部纹样默认从 `C_Com_Btn_Efe02` / `C_Com_Btn_Efe06` 裁切到弧线内侧轮廓。

### 3.4 房间胶囊按钮 `LovePlusPillButton`

带 `map_icon_plus_RGBA4_NEW` 加号底纹的内部胶囊按钮（`internal`），供地图/房间及只读调试面板等特定界面使用；常规弹窗白底按钮请优先使用 `LovePlusStandardButton`。

---

## 四、菜单行与选项组件

所有 `LovePlusOptionMenuItem` 变体均共享统一交互契约：支持 `Selected` 持久高亮，按住时视觉层整体向右下位移 `(2, -2)` 且点击命中区固定，松开或禁用后自动复位；视觉子节点位于 `Option Menu Visual`，调用方请始终通过公开属性 `Label` 与 `targetGraphic` 访问。

### 4.1 独立选项菜单行 `LovePlusOptionMenuItem.Create` & `CreateLplus`

![独立选项菜单行的左对齐、居中和选中样例](assets/ui-components/option-menu.png)

按原版 `common_flame_RGBA4`（`218 × 44`）两端弧线轮廓与渐变底影绘制，宽度变化时仅伸缩中段。

```csharp
var option = LovePlusOptionMenuItem.Create(
    parent, uiFont, "Open Map", "查看地图",
    new Vector2(0, -48), OpenMap,
    width: 186, alignment: TextAnchor.MiddleCenter, height: 44);
option.Selected = isCurrentChoice;

// L+ 紧凑单行变体（默认 218 × 36，左对齐）
var lplusItem = LovePlusOptionMenuItem.CreateLplus(
    parent, uiFont, "Lplus Entry", "前往约会", OpenDate);
```

- 默认宽 `218`、高 `44`（可通过可选 `height` 缩放轮廓与阴影）、默认字号 `14`、支持 `MiddleLeft` / `MiddleCenter`。

### 4.2 房间纹理选项行 `LovePlusOptionMenuItem.CreatePatterned`

![房间纹理选项行的普通与按压状态](assets/ui-components/patterned-option-menu.png)

在 `Create` 几何轮廓内部叠铺原版 `Todo/Quest_Btn01_base` 十字底纹（可传 `pattern` / `patternUv` 覆盖），用于邮件铃声分类、WEB、地图、我的数据、ToDo 等列表入口。

```csharp
var category = LovePlusOptionMenuItem.CreatePatterned(
    parent, uiFont, "Ringtone Category", "女友的邮件",
    LovePlusOptionMenuItem.PatternedRowPosition(index: 0, count: 5), OpenRingtones);
```

- **统一规格**：默认 `218 × 44`、字号 `PatternedFontSize`（`13`）、默认居中对齐、垂直堆叠行距 `PatternedRowSpacing`（`48`，含 `4` 单位间距）。**请直接调用 `PatternedRowPosition(index, count, centerY)` 排版，不要在各页面复制字号和行距常量。**

### 4.3 邮件纹理菜单行 `LovePlusOptionMenuItem.CreateMail`

![邮件纹理菜单行的选中、按压和窄行裁切样例](assets/ui-components/mail-menu.png)

按 `Mail_Btn02_Off`（`200 × 32`）绘制白底与右下投影，中心等比贴合 `LovePlusDemo/UI/Mail/milmnu_plus` 纹理（宽行露白、窄行自动裁切），默认字号 `12`。

```csharp
var reply = LovePlusOptionMenuItem.CreateMail(
    parent, uiFont, "Reply", "回复",
    new Vector2(0, -48), Reply, width: 126, alignment: TextAnchor.MiddleCenter);
```

### 4.4 数据面板菜单行 `LovePlusOptionMenuItem.CreateDataPlate`

![数据面板菜单行的普通、选中和按压样例](assets/ui-components/data-plate.png)

按 `Com_Dataplate01` / `Com_Dataplate_Efe`（`196 × 40`）绘制，常态白底配 3px 灰边，选中/按住时切换青色边框并在右内侧保留细高光，默认字号 `14`。

```csharp
var profile = LovePlusOptionMenuItem.CreateDataPlate(
    parent, uiFont, "Profile", "个人资料",
    new Vector2(0, -48), OpenProfile, alignment: TextAnchor.MiddleCenter);
profile.Selected = isCurrentChoice;
```

### 4.5 经典菜单与窗口项 `LovePlusOptionMenuItem.CreateClassic`

![多窗口菜单、带阴影菜单、白底条目和窗口面板](assets/ui-components/classic-menu.png)

由 Unity 网格实时绘制的四款原版经典样式，省略 `onClick` 时可作为纯静态条目或文字展板使用，默认居中、字号 `14`。

| `LovePlusClassicMenuStyle` | 原版参考素材 | 默认宽 × 高 | 视觉特征 |
| --- | --- | --- | --- |
| `MultiWindow` | `Com_MultiWin_W01_01.png` | `232 × 72` | 半透明棋盘格、白边及右下阴影，按住/选中切青蓝边框 |
| `ShadowButton` | `Com_btn_Shadow.png` | `160 × 38` | 白底及右下细阴影，按住/选中显示青蓝边框 |
| `PlainButton` | `Com_btn_base.png` | `156 × 34` | 简洁白色小圆角底 |
| `Window` | `Com_Win01.png` | `256 × 88` | 白底、灰色斜面与右下投影 |

```csharp
var menu = LovePlusOptionMenuItem.CreateClassic(
    parent, uiFont, "Classic Menu", "打开菜单", new Vector2(0, -48),
    LovePlusClassicMenuStyle.MultiWindow, OpenMenu);
menu.Selected = isCurrentChoice;
```

### 4.6 圆环图标菜单行 `LovePlusIconMenuItem.Create`

![圆环图标菜单行在普通与按压时的圆环颜色和位置](assets/ui-components/icon-menu.png)

房间主菜单的标准图标行，按 `main_flame_RGBA4` 拟合连续斜切外轮廓、五枚半透明「＋」底纹与左侧正圆图标槽。

```csharp
var chat = LovePlusIconMenuItem.Create(
    parent, uiFont, "Chat Menu", "聊天记录", chatIcon,
    new Vector2(0, -48), OpenChat, width: 224);

// 支持多帧图标轮播或切回静态图
chat.SetIconFrames(new Texture[] { chatIcon, alternateIcon }, interval: 0.6f);
chat.SetIcon(chatIcon);
```

- **尺寸与行距**：默认 `224 × 56`（`ReferenceWidth` / `ReferenceHeight`），最小宽度 `112`（`MinimumWidth`），推荐垂直堆叠行距 `ReferenceRowSpacing`（`48.5`）。
- **文字与反馈**：深灰 `#3C3C3C`，默认 `16` 号（Best Fit `10–16`）；按住时圆环切换青蓝色并整体向右下位移 `(2, -2)`；禁用时整项 RGB 乘 `128/255` 同步变灰。

### 4.7 电话图标菜单行 `LovePlusIconMenuItem.CreateTelephone`

![电话图标菜单行的普通状态与青色双边框按压状态](assets/ui-components/telephone-menu.png)

按 `Tel_Btn01_Off` / `Tel_Btn01_Line` 绘制，白面叠加 `game_icon_plus_RGBA4_NEW` 底纹，默认 `224 × 52`（支持传入 `height` 与 `fontSize` 自定义），按住时条身与圆框双变 `#77FFFF` 并向右下位移 `(2, -2)`。

```csharp
var calls = LovePlusIconMenuItem.CreateTelephone(
    parent, uiFont, "Call Log", "通话记录", phoneIcon,
    new Vector2(0, -48), OpenCallLog, height: 52, fontSize: 14);
calls.SetIconScale(0.85f); // 仅缩小前景图标，保持圆框与点击热区不变
```

### 4.8 短图标菜单行 `LovePlusIconMenuItem.CreateCompact`

![短图标菜单行的普通与按压状态](assets/ui-components/compact-icon-menu.png)

用于房间底部/侧边紧凑入口（如「特殊」「睡觉」），条身参考 `102 × 34`、画幅 `102 × 38`（含投影），默认字号 `15`（Best Fit `10–15`），按住时圆环变青蓝并下移 `1` 单位。

```csharp
var special = LovePlusIconMenuItem.CreateCompact(
    parent, uiFont, "Special", "特殊", blueHeartIcon,
    new Vector2(0, -48), OpenSpecial, iconFillsBadge: false);

// 动态在心形圆环与自带底板图标（如「睡觉」）间切换
special.SetCompactIconFillsBadge(true);
```

### 4.9 通用编号选择框 `LovePlusChoiceButton`

![宽松型和紧凑型的普通、按压、选中与禁用状态](assets/ui-components/choice-buttons-comparison.png)

纯 Unity UI 网格（`LovePlusChoiceGraphic`）与实时字体绘制，无外部贴图依赖，专用于剧情分支与带编号列表选项。

| `LovePlusChoiceStyle` | 默认宽 × 高 | 特点与适用场景 |
| --- | --- | --- |
| `Spacious` | `240 × 56` | 宽松型：两端外鼓圆弧、白/淡蓝/内白三层描边与右端圆头编号，适合多行或长句选项 |
| `Compact` | `240 × 34` | 紧凑型：左端浅弧、右侧大圆编号，适合单行精简选项 |

```csharp
var spacious = LovePlusChoiceButton.Create(
    parent, uiFont, "Spacious Choice", "咱也一起去不行吗？", new Vector2(0, 60), ChooseFirst,
    number: 1, style: LovePlusChoiceStyle.Spacious, size: new Vector2(240, 56),
    fontSize: 11, autoFit: false);

var compact = LovePlusChoiceButton.Create(
    parent, uiFont, "Compact Choice", "加油哦", new Vector2(0, -20), ChooseSecond,
    number: 2, style: LovePlusChoiceStyle.Compact);

compact.Selected = isCurrentChoice;
compact.Number = null; // 隐藏编号并将正文区向右扩展
compact.Number = 3;    // 恢复编号（公开 API 使用 1-based 编号）
```

**关键行为说明**：
- **尺寸约束**：宽 `≥ 72`、高 `≥ 24`（有限值）；修改实例宽高时边框、圆弧与编号自动重排，不拉伸模糊。
- **字号与字体隔离**：默认正文字号 **`11`**（`autoFit: true` 时在 `min(8, fontSize)..fontSize` 间适配）；`Spacious` 正文与两种编号固定使用内置「寒蝉全圆体」（不随全局剧情字体覆盖），`Compact` 正文默认绑定 `LovePlusFontRole.Story`（可通过 `fontRole` 或 `labelFontOverride` 覆盖）。
- **剧情组自动选型**：`LovePlusDialoguePresenter` 在展示整组选项前先检测全部文案——任一项换行或折行时整组统一用 `Spacious`，全员单行则统一用 `Compact`。
- **剧情兼容入口**：`LovePlusDialogueChoiceButton.Create(parent, font, name, zeroBasedIndex, ...)` 内部直接委托 `LovePlusChoiceButton`，自动将 `0`-based 索引转为 `1`-based 显示编号。

---

## 五、窗口面板与对话框

### 5.1 窗口底板 `LovePlusWindowFrame.Create`

![窗口底板的深浅底色、纹样与尺寸样例](assets/ui-components/window-styles.png)

> 总览图展示前 10 款原版窗口的原尺寸（左）与调整尺寸（右）效果；第 11 款全圆角变体见下方独立图例。

| 编号与 `LovePlusWindowStyle` | 预览名称 | 原版参考素材 | 默认宽 × 高 | 典型用途 |
| --- | --- | --- | --- | --- |
| [1. `InventoryPattern`](#window-inventory-pattern) | 道具纹理窗 | `Item_Win01a.png` | `221 × 189` | 礼物/物品半透明点纹列表（顶直角底圆角） |
| [2. `PopupOutline`](#window-popup-outline) | 道具空框 | `Item_Popup_01b.png` | `176 × 136` | 纯三层灰边透明框 |
| [3. `ItemPanel`](#window-item-panel) | 道具白底面板 | `ItemPanel01_base.png` | `240 × 232` | 无边框纯白圆角底板 |
| [4. `TelephoneGlass`](#window-telephone-glass) | 电话半透明窗 | `Tel_Win01a.png` | `232 × 216` | 灰边 + 均匀半透明白底 |
| [5. `TelephoneGray`](#window-telephone-gray) | 电话灰底窗 | `Tel_Win01c.png` | `214 × 232` | 白边 + 不透明灰底 + 右下投影 |
| [6. `TelephoneDialog`](#window-telephone-dialog) | 电话对话框 | `Tel_Win01d.png` | `222 × 224` | 点纹正文（配合 `CreateTelephoneDialog` 带顶栏） |
| [7. `TelephonePlus`](#window-telephone-plus) | 电话十字窗 | `Tel_Win01.png` | `220 × 148` | 灰边白底 + 淡蓝十字（如电话预约选时） |
| [8. `PlayData`](#window-play-data) | 游玩数据窗 | `PlayData_Pnl01.png` | `216 × 200` | 无灰边白底 + 十字/点阵/心形 |
| [9. `ItemPopupPlus`](#window-item-popup-plus) | 道具十字窗 | `Item_Popup_01a.png` | `232 × 181` | 灰边大圆角白底 + 明显蓝十字与灰点阵 |
| [10. `MailPopup`](#window-mail-popup) | 邮件弹窗 | `Mail_Popup01.png` | `216 × 184` | 上灰下青斜阴影 + 深浅蓝十字/心形 |
| [11. `InventoryPatternRounded`](#window-inventory-pattern-rounded) | 全圆角纹理窗 | `Item_Win01a.png` 适配 | `221 × 189` | 四角全圆角半透明点纹列表窗 |

#### 创建、纵向滚动与动态改尺寸

```csharp
var frame = LovePlusWindowFrame.Create(
    parent, "Call Window", LovePlusWindowStyle.InventoryPatternRounded,
    Vector2.zero, new Vector2(221, 189));

// 一键挂载带自动淡出浅灰滚动条的纵向 ScrollRect
var scroll = frame.CreateVerticalScroll(contentHeight: 300);
// 将菜单项或正文放进 scroll.content 下即可

// 动态改变窗口宽高（最小 24×24）：点纹周期与纹样大小保持恒定，不拉伸失真
frame.rectTransform.sizeDelta = new Vector2(201, 205);
```

![游戏背景上的窗口静止、滚动和调整尺寸效果](assets/ui-components/window-scroll-and-resize.png)

- 省略 `size` 时采用 `LovePlusWindowFrame.ReferenceSize(style)`（包含透明留边）；改尺寸时视口、滚动条与纹样分布自动同步更新。

#### 11 种样式独立图例（统一按 `201 × 205` 在真实房间背景上对比）

> 图中白色的列表行是演示用的 `LovePlusOptionMenuItem`，不属于窗口皮肤本身；请重点观察外框、透明度、阴影与底板纹样。

<a id="window-inventory-pattern"></a>
##### 1. `InventoryPattern` — 道具纹理窗
<img src="assets/ui-components/window-inventory-pattern.png" width="260" alt="InventoryPattern">

- 参考 `Item_Win01a.png`（默认 `221 × 189`）。灰青边框，**顶直角、底圆角**，内部为 `5 × 5` 周期半透明细点纹（alpha `187` / `136`），可透出房间背景；改尺寸点纹周期不变。

<a id="window-popup-outline"></a>
##### 2. `PopupOutline` — 道具空框
<img src="assets/ui-components/window-popup-outline.png" width="260" alt="PopupOutline">

- 参考 `Item_Popup_01b.png`（默认 `176 × 136`）。仅绘制三层灰边（灰度 `186 / 150 / 80`），中心**完全透明**无底色。

<a id="window-item-panel"></a>
##### 3. `ItemPanel` — 道具白底面板
<img src="assets/ui-components/window-item-panel.png" width="260" alt="ItemPanel">

- 参考 `ItemPanel01_base.png`（默认 `240 × 232`）。纯白不透明圆角面板，无灰边和纹样；画幅含约左右 `7`、上下 `10` 的透明留边。

<a id="window-telephone-glass"></a>
##### 4. `TelephoneGlass` — 电话半透明窗
<img src="assets/ui-components/window-telephone-glass.png" width="260" alt="TelephoneGlass">

- 参考 `Tel_Win01a.png`（默认 `232 × 216`）。不透明灰色圆角框内填均匀半透明白（alpha `68/255`），微微提亮背景且无点纹。

<a id="window-telephone-gray"></a>
##### 5. `TelephoneGray` — 电话灰底窗
<img src="assets/ui-components/window-telephone-gray.png" width="260" alt="TelephoneGray">

- 参考 `Tel_Win01c.png`（默认 `214 × 232`）。不透明灰底（RGB `123`）配白色外框与右下柔化黑影，完全遮挡背景（勿与半透明的 `TelephoneGlass` 混淆）。

<a id="window-telephone-dialog"></a>
##### 6. `TelephoneDialog` — 电话对话框
<img src="assets/ui-components/window-telephone-dialog.png" width="260" alt="TelephoneDialog">

- 参考 `Tel_Win01d.png`（默认 `222 × 224`）。灰青框 + 半透明点纹正文；注意 `Create` 仅建底板，需要顶部固定标题栏与分隔线请调用 [`CreateTelephoneDialog`](#52-带固定标题的电话对话框-lovepluswindowframecreatetelephonedialog)。

<a id="window-telephone-plus"></a>
##### 7. `TelephonePlus` — 电话十字窗
<img src="assets/ui-components/window-telephone-plus.png" width="260" alt="TelephonePlus">

- 参考 `Tel_Win01.png`（默认 `220 × 148`）。灰框（厚 `3`、圆角 `5`）白底，配浅蓝十字与稀疏灰点阵（无心形），用于电话预约选时等矮窗。

<a id="window-play-data"></a>
##### 8. `PlayData` — 游玩数据窗
<img src="assets/ui-components/window-play-data.png" width="260" alt="PlayData">

- 参考 `PlayData_Pnl01.png`（默认 `216 × 200`）。**无灰边**纯白圆角底，叠铺蓝色十字、灰点阵与点阵心形。

<a id="window-item-popup-plus"></a>
##### 9. `ItemPopupPlus` — 道具十字窗
<img src="assets/ui-components/window-item-popup-plus.png" width="260" alt="ItemPopupPlus">

- 参考 `Item_Popup_01a.png`（默认 `232 × 181`）。灰框（厚 `3`、圆角 `8`）白底，蓝色十字与灰点阵比 `TelephonePlus` 更鲜明，无心形。

<a id="window-mail-popup"></a>
##### 10. `MailPopup` — 邮件弹窗
<img src="assets/ui-components/window-mail-popup.png" width="260" alt="MailPopup">

- 参考 `Mail_Popup01.png`（默认 `216 × 184`）。无常规四边灰框，改用**上缘灰斜影 + 下缘青斜影**（改宽时等厚延展），面内含深浅两档蓝十字、灰点阵与心形。

<a id="window-inventory-pattern-rounded"></a>
##### 11. `InventoryPatternRounded` — 全圆角纹理窗
<img src="assets/ui-components/window-inventory-pattern-rounded.png" width="260" alt="InventoryPatternRounded">

- 项目适配变体（默认 `221 × 189`）。复用 `InventoryPattern` 配色与 `5 × 5` 点纹，但**顶部与底部四角均为 `8` 单位圆角**且点纹严格内裁。

### 5.2 带固定标题的电话对话框 `LovePlusWindowFrame.CreateTelephoneDialog`

![电话对话框静止时的布局与滚动时的固定标题](assets/ui-components/telephone-dialog.png)

```csharp
var (dialog, scroll) = LovePlusWindowFrame.CreateTelephoneDialog(
    parent, font, "Call History", Vector2.zero,
    contentHeight: 300, title: "通话记录", size: new Vector2(222, 224));
```

- 传入 `title` 时在顶部固定绘制 alpha `221/255` 白底标题区与灰分隔线，下方正文独立滚动（带标题高度需 `≥ 44`）；省略 `title` 时正文直接从上框内侧开始。

### 5.3 通用信息对话框 `LovePlusInformationDialog.Create`

![信息对话框的确认、多行提示和保存中状态](assets/ui-components/information-dialog.png)

参考原版 `C_Com_Win01`（`228 × 198`）绘制白底圆角、灰边、淡影、点阵与底部纹样，统一承载确认弹窗、提示弹窗、教程弹窗与保存中弹窗。

```csharp
var dialog = LovePlusInformationDialog.Create(
    parent, font, "Save Confirmation", Vector2.zero,
    title: "I N F O R M A T I O N", subtitle: null);

dialog.ShowConfirmation("要保存存档吗？", onConfirm, onCancel, confirmLabel: "是", cancelLabel: "否");
dialog.ShowAcknowledgement("保存完成。", onOk, label: "O K");
dialog.ShowMessage("请稍候，正在处理…");
dialog.ShowLoading("正在保存存档…");
```

- **排版与滚动**：正文固定 `14` 号常规字重（不自动缩字），支持 `\n` 与自动折行，超出高度时正文区纵向滚动、底部按钮保持固定；可选 `subtitle` 在标题下增加固定副标题。
- **公开子件**：`TitleLabel`、`MessageLabel`、`CancelButton`、`ConfirmButton`（内置 `LovePlusStandardButton`）与 `LoadingIndicator`（内置蓝色 `LovePlusLoadingSpinner`）。
- **模态遮罩约束**：需要全屏拦截输入时，请将模态遮罩挂在根 Canvas 下以覆盖顶栏与安全区，并在页面禁用/销毁时一并清理遮罩，防止残留透明阻挡层。

---

## 六、转场过渡与加载指示

### 6.1 整屏白屏 / 黑屏过渡 `LovePlusScreenTransition`

统一的整屏渐白 / 渐黑遮罩（排序层 `32760` + 独立 `GraphicRaycaster`），全程使用不受 `Time.timeScale` 影响的时间，无需任何外部贴图，覆盖整个屏幕（含安全区外与 HUD 顶/底栏）。

```csharp
// 必须挂在持久整屏 Canvas 上，切勿挂在即将销毁或隐藏的子页面上
var transition = LovePlusScreenTransition.ForCanvas(rootCanvas);

IEnumerator SwitchPage(bool useBlack)
{
    if (transition.IsRunning) yield break;

    var color = useBlack
        ? LovePlusScreenTransition.TransitionColor.Black
        : LovePlusScreenTransition.TransitionColor.White;

    // 1. 开始渐遮（默认 1.0s）
    transition.Cover(seconds: 1f, color: color);
    while (!transition.IsCovered) yield return null;

    // 2. 只有到达 IsCovered（不透明帧已提交）后，才能执行同步重活或切换页面
    yield return PrepareDestinationPage();

    // 3. 渐显目标页：
    //    - Reveal(seconds, minimumWhiteSeconds): 自动沿用本次颜色，保证纯色最少停留 0.5s
    //    - Finish(seconds): 等价 Reveal(seconds, 0)，准备就绪后立即渐显，不额外等待
    transition.Reveal(seconds: 1f, minimumWhiteSeconds: 0.5f);
    while (transition.IsRunning) yield return null;
}

// 同步短切换快捷入口（0.16s 渐遮 / 0.22s 渐显，异常自动清理遮罩）
transition.Play(ChangePageSync, color: LovePlusScreenTransition.TransitionColor.White);
```

**关键契约**：
- **严禁同帧阻塞**：必须在 `while (!transition.IsCovered) yield return null;` 之后再开始耗时同步加载，否则首帧遮罩来不及渲染。
- **状态与取消**：`Phase` 取值 `Idle` / `Covering` / `Covered` / `Revealing`；`IsRunning` 在等待就绪期间也为 `true`；`CurrentColor` / `Opacity` / `Surface` 供调试检查。
- **独占清理**：异常中止或停止调用协程时必须调用 `Cancel()` 释放遮罩，但只能由**当前占用者**取消，禁止其他页面销毁时无条件 `Cancel()` 打断正在进行的切换。

### 6.2 圆点加载动画 `LovePlusLoadingSpinner.Create`

![白色和淡青蓝色圆点加载动画](assets/ui-components/loading.gif)

```csharp
var spinner = LovePlusLoadingSpinner.Create(
    parent, "Loading", LovePlusLoadingColor.Blue, Vector2.zero, size: 64);
```

- 提供 `White` 与 `Blue` 两色（参考 `Download_Obj01`），默认 `64 × 64`，8 颗透明度渐变圆点每 `2.4` 秒顺时针旋转一周（不受 `Time.timeScale` 影响）。

### 6.3 启动与读档整屏加载页 `LovePlusStartupSequenceController`

启动及存档读档的整屏白底 8 帧心形加载页采用引用计数句柄管理：
- `HoldLoading()`：立即透明拦截输入，耗时超过 **`250ms`** 后再显示白底心形页（短操作不闪烁）；若期间剧情淡变正在播放或遮罩可见，自动退回透明状态继续拦截输入。
- `HoldVisibleLoading(showHeart: true)`：立即显示白底加载页，适用于读档确认等需即时反馈的入口。
- 两者均返回可重复安全释放的 `IDisposable`；所有 hold 全部释放后自动关闭，单个操作结束不会提前关掉其他并发加载。显式 `ShowLoading()` 需配对 `HideLoading()`。

---

## 七、字号与尺寸定制速查

> **局部修改不影响全局**：直接修改实例的 `Label` 或 `RectTransform` 只影响该实例本身；不要通过修改公共组件默认值来适配单个页面。

### 7.1 默认尺寸、字号与高度调整行为总表

| 组件 / 创建方法 | 默认宽 × 高 | 初始字号 | 默认 Best Fit | 改高度 / 改字号要点 |
| --- | --- | --- | --- | --- |
| `LovePlusTitleBar.Create` | `240 × 28` | `12` | 开启（`8–12`） | 固定高；调 `topInset` 改距顶位置 |
| `LovePlusStandardButton.Create` | 传参（基准 `94 × 37`） | `16` | 开启（`8–16`） | 固定字号需先设 `resizeTextForBestFit = false` |
| `LovePlusTexturedButton.Create` | 传参 | `13` | 关闭 | 创建时可传 `fontSize` / `padding` |
| `LovePlusTexturedButton.CreateArced` | 按高推算（基准 `82 × 32`） | `round(14×h/32)` | 关闭 | 仅传 `height` 等比缩放；保持 1–4 字单行 |
| `LovePlusOptionMenuItem.Create` | `218 × 44` | `14` | 关闭 | 支持 `height` 参数同步缩放底板与阴影 |
| `LovePlusOptionMenuItem.CreateLplus` | `218 × 36` | `14` | 关闭 | 支持 `width` / `height` 参数 |
| `LovePlusOptionMenuItem.CreatePatterned` | `218 × 44` | `13` | 关闭 | 统一用 `PatternedRowPosition` 排版（行距 `48`） |
| `LovePlusOptionMenuItem.CreateMail` | `200 × 32` | `12` | 关闭 | `SetSizeWithCurrentAnchors` 改高同步缩放纹理 |
| `LovePlusOptionMenuItem.CreateDataPlate` | `196 × 40` | `14` | 关闭 | 圆角面板跟随矩形高度，边宽固定 |
| `LovePlusOptionMenuItem.CreateClassic` | 见 [4.5 节](#45-经典菜单与窗口项-loveplusoptionmenuitemcreateclassic) | `14` | 关闭 | 4 种变体留边不同，调整高度须逐变体核验 |
| `LovePlusIconMenuItem.Create` | `224 × 56` | `16` | 开启（`10–16`） | 固定高度与圆环尺寸；行距建议 `48.5` |
| `LovePlusIconMenuItem.CreateTelephone` | `224 × 52` | `16` | 开启（`10–16`） | 支持创建时传 `height` 与 `fontSize` |
| `LovePlusIconMenuItem.CreateCompact` | `102 × 38` | `15` | 开启（`10–15`） | 固定尺寸（条身 `34` + 投影 `4`） |
| `LovePlusChoiceButton.Create` | `240 × 56` / `240 × 34` | `11` | 开启（`min(8,fs)–fs`） | 宽 `≥ 72`、高 `≥ 24` 自由重绘；支持 `autoFit: false` |

### 7.2 常见定制示例

```csharp
// 1. 固定普通按钮字号（必须关闭 Best Fit，否则可能仍被缩小）
confirm.Label.resizeTextForBestFit = false;
confirm.Label.fontSize = 18;

// 2. 调整开启 Best Fit 的图标菜单字号上限
chat.Label.resizeTextForBestFit = true;
chat.Label.fontSize = 18;
chat.Label.resizeTextMinSize = 12;
chat.Label.resizeTextMaxSize = 18;

// 3. 修改邮件行或数据面板的单个实例高度
var replyRect = (RectTransform)reply.transform;
replyRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 40);
reply.Label.fontSize = 16;

// 4. 等比缩放固定轮廓项（宽度、阴影、字号与点击热区同步缩放，需宿主同步调整行距）
item.transform.localScale = Vector3.one * (52f / 44f);
```

---

## 八、业务复用复合组件速览

以下组件面向特定子系统封装，二次开发相关页面时请直接复用，不要重新实现：

| 组件 | 位置 / 用法要点 |
| --- | --- |
| **日程四维属性面板** `ScheduleAbilityPanel` | 好友与恋人日程共用的两行四项（运动/知识/感性/魅力）面板，传入 `currentAbilities` 与 `projectedDeltas` 展示进度条、6 心区间与 UP/DOWN 预测（预测不耗随机数、不扣行动点、不写档）。 |
| **商品 / 食品详情卡** `LovePlusItemDetailCard` | 复用原版 `240 × 144` 信息卡，调用方传入皮肤纹理与可见边界，`Show(name, description, amount)` 仅刷新文本与显隐，`VisibleSize` 供等比布局。 |
| **店铺商品格换肤** `LovePlusShopProductButton` | 通过 `Attach(texturedButton, skin, category, artwork)` 附着到现有 `LovePlusTexturedButton`，按 `LovePlusShopUiAssets.Load(actualShopIndex)` 切换不同店铺配色与 8 倍高清图；`Selected` 仅控游标，不扣款。 |
| **礼物选择与物品详情** `LovePlusGiftSelectionPanel` / `LovePlusInventoryPanelUi` | 使用 `InventoryPattern` 底板、`LovePlusOptionMenuItem` 与 `CreateArced` 返回/确定按钮；`ShowDetail(..., confirmed: callback)` 切换为选择型详情，未传回调时保持纯浏览模式。 |
| **共用日历** `LovePlusOriginalCalendarUi` | 电话预约与旅行邀请共用。**注意区分事件**：`DateActivated` 仅在玩家点选日期时触发，而 `onSelected` 还会因翻月光标变动触发，严禁用 `onSelected` 直接自动提交。 |
| **主页来电提示动画** `LovePlusMyroomButtonAnimator.Attention` | 驱动房间主条目 `act03` 提示循环与移动听筒节点，与按下/取消、禁用及集体退场由同一 owner 协调。 |
| **朋友进度只读调试窗** `LovePlusFriendProgressPanel` | `Create(parent, canvas, font)` + `Show(capture, selectedGirl, closed)`，复用 `LovePlusWindowFrame` 与 `LovePlusPillButton`，纯只读无写档能力。 |

---

## 九、核心源码与自动化验证入口

### 9.1 组件源码索引

- 标题栏：[LovePlusTitleBar.cs](../../Assets/LovePlusDemo/Scripts/LovePlusTitleBar.cs)
- 按钮：[LovePlusStandardButton.cs](../../Assets/LovePlusDemo/Scripts/LovePlusStandardButton.cs) · [LovePlusTexturedButton.cs](../../Assets/LovePlusDemo/Scripts/LovePlusTexturedButton.cs) · [LovePlusPillButton.cs](../../Assets/LovePlusDemo/Scripts/LovePlusPillButton.cs) · [LovePlusChevronButton.cs](../../Assets/LovePlusDemo/Scripts/LovePlusChevronButton.cs)
- 菜单与选择框：[LovePlusOptionMenuItem.cs](../../Assets/LovePlusDemo/Scripts/LovePlusOptionMenuItem.cs) · [LovePlusIconMenuItem.cs](../../Assets/LovePlusDemo/Scripts/LovePlusIconMenuItem.cs) · [LovePlusChoiceButton.cs](../../Assets/LovePlusDemo/Scripts/LovePlusChoiceButton.cs) · [LovePlusDialogueChoiceButton.cs](../../Assets/LovePlusDemo/Scripts/LovePlusDialogueChoiceButton.cs)
- 窗口与弹窗：[LovePlusWindowFrame.cs](../../Assets/LovePlusDemo/Scripts/LovePlusWindowFrame.cs) · [LovePlusInformationDialog.cs](../../Assets/LovePlusDemo/Scripts/LovePlusInformationDialog.cs)
- 过渡与加载：[LovePlusScreenTransition.cs](../../Assets/LovePlusDemo/Scripts/LovePlusScreenTransition.cs) · [LovePlusLoadingSpinner.cs](../../Assets/LovePlusDemo/Scripts/LovePlusLoadingSpinner.cs) · [LovePlusStartupSequenceController.cs](../../Assets/LovePlusDemo/Scripts/LovePlusStartupSequenceController.cs)
- 基础设施：[LovePlusFontBinding.cs](../../Assets/LovePlusDemo/Scripts/LovePlusFontBinding.cs) · [LovePlusUiOverlayLayer.cs](../../Assets/LovePlusDemo/Scripts/LovePlusUiOverlayLayer.cs) · [LovePlusHighDefinitionUiImage.cs](../../Assets/LovePlusDemo/Scripts/LovePlusHighDefinitionUiImage.cs) · [LovePlusHighDefinitionUiRawImage.cs](../../Assets/LovePlusDemo/Scripts/LovePlusHighDefinitionUiRawImage.cs)

### 9.2 组件与图形冒烟测试

修改公共 UI 组件后，建议在 Unity Batchmode 下运行对应冒烟测试（日志与截图统一输出至 `Builds/tmp/` 或 `Builds/Validation/`，**禁止使用 `build/`**）：

```sh
# 1. 组件预览、按压/禁用/高清状态保留与设置页回归
"$UNITY_BIN" -batchmode -projectPath "$PWD" \
  -executeMethod LovePlus.Demo.Editor.LovePlusGameSettingsSmokeTest.RunFromCommandLine \
  -logFile Builds/tmp/smoke-ui-settings.log

# 2. 多画幅（720×1280 / 720×1600）标准与高清视觉回归截图（需渲染，勿加 -nographics）
"$UNITY_BIN" -batchmode -projectPath "$PWD" \
  -executeMethod LovePlus.Demo.Editor.LovePlusGameSettingsSmokeTest.RunVisualFromCommandLine \
  -logFile Builds/tmp/smoke-ui-visual.log

# 3. 编号选择框四态与尺寸/字体隔离验证（需渲染，勿加 -nographics）
LOVEPLUS_CHOICE_UI_OUTPUT="$PWD/Builds/tmp/choice-ui" \
"$UNITY_BIN" -batchmode -projectPath "$PWD" \
  -executeMethod LovePlus.Demo.Editor.LovePlusChoiceButtonSmokeTest.RunFromCommandLine \
  -logFile Builds/tmp/smoke-choice-button.log

# 4. 整屏白/黑过渡与 HUD 遮罩验证（需渲染，勿加 -nographics）
"$UNITY_BIN" -batchmode -projectPath "$PWD" \
  -executeMethod LovePlus.Demo.Editor.LovePlusScreenTransitionSmokeTest.RunFromCommandLine \
  -logFile Builds/tmp/smoke-screen-transition.log
```
