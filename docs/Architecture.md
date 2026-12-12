# 技术说明

## 项目结构

`DeskNest.Core` 保存布局模型、虚拟资源的增删移动、排序搜索和 JSON 持久化。核心代码不依赖 WPF。

`DeskNest` 提供 WPF 界面。应用入口负责装配服务、管理组件窗口和托盘生命周期。组件视图模型用 CommunityToolkit.Mvvm 管理分页命令和筛选状态，三种形态读取同一个分组。Windows 集成层通过系统关联打开文件与快捷方式，优先读取资源自身的 Shell 图标。读取失败时依次尝试文件类型图标和系统通用图标。后台图标读取限制并发，每个组件只缓存有限的成功结果。切换页面或关闭窗口会取消等待中的加载。Win32 图标句柄在复制位图后释放。[Microsoft Shell API](https://learn.microsoft.com/en-us/windows/win32/api/shellapi/nf-shellapi-shgetfileinfow)

`DeskNest.Tests` 验证资源引用、配置和天气响应解析。`tools` 下有独立桌面原型和应用级冒烟测试，使用临时数据。运行异常写入当前用户的数据目录，日志包含本机诊断信息并轮换。

## 布局文件

版本 1 的 JSON 包含全局主题和组件显示开关，每组保存形态、锁定、折叠、坐标、尺寸、排序、外观以及资源的路径与别名。可选的 `Widgets` 字段保存小组件类型、坐标、锁定、天气城市和计划条目。旧布局缺少该字段时加载为空。无版本布局使用版本 0 读取规则并在下一次保存写成版本 1。高于 1 的版本会阻止加载。保存先在同目录写入唯一临时文件并刷盘，再替换主文件和备份。主文件损坏时尝试读取备份，下次保存时保留损坏的主文件。单实例保护与原子文件替换共同限制并发写入。

原地收纳仅处理当前用户桌面直接包含的文件和目录。先保存分组，再在 `DesktopVisibility` 记录并刷盘原路径和文件标识。通过 Windows 文件句柄增加 Hidden 属性，然后通知 Windows Shell 刷新。仅隐藏目录自身，文件内容、子项和路径都保持原状。恢复前比对文件标识，遇到路径被同名项目占用时保留其属性。Windows 的隐藏项目显示设置由用户控制。[Windows 文件属性](https://learn.microsoft.com/en-us/dotnet/api/system.io.fileattributes) · [Shell 刷新通知](https://learn.microsoft.com/en-us/windows/win32/api/shlobj_core/nf-shlobj_core-shchangenotify)

1.1 版 `Shortcuts` 收纳目录继续可读。用户可从托盘选择把旧快捷方式迁回原路径后再原地隐藏。同名冲突时保留两份。恢复入口独立于布局文件，即使分组记录丢失，仍可查看已收纳的项目。

## Windows 桌面

分组与小组件维持在 Windows 桌面图标窗口上方的 Z 顺序，普通应用可以覆盖它们。点击组件时可以取得键盘焦点，组件仍留在桌面层。Explorer 移动桌面图标窗口时，DeskNest 会同步组件层级，支持 Win+D 显示桌面。组件保留独立的 WPF 窗口和原生输入，设置窗口及编辑对话框按普通窗口显示。[Win32 窗口层级](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowpos)

位置使用 Windows 虚拟屏幕像素坐标，尺寸使用 WPF 设备无关单位。程序声明 PerMonitorV2，按屏幕排列、分辨率和缩放保存手动布局。显示配置变化或从休眠恢复时，优先使用当前配置的布局。首次切换时，手动放置的组件依据原工作区按比例调整，自动放置的小组件重新分列。旧布局的坐标能对应到当前屏幕时，会记录该屏幕作为适配基准。

单击资源会请求 Windows Shell 使用默认关联打开。应用直接交给 Shell 打开 .lnk 与 .url。普通 .lnk 的参数与工作目录由 Shell 按快捷方式定义使用。Microsoft Store / AppsFolder 的系统标识直接添加尚未实现。开机启动由用户从界面启用，写入当前用户 Run 键。使用托盘退出时释放通知图标、互斥量与系统事件订阅。

