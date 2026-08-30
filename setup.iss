[Setup]
AppId={{B8E3F9A2-7C4D-4E6F-8A1B-3D5C9F2E7A01}
AppName=MirrorSync
AppVersion=0.0.2
AppPublisher=ZYF
DefaultDirName={autopf}\MirrorSync
DefaultGroupName=MirrorSync
OutputDir=D:\deepseek harness\MirrorSync\installer
OutputBaseFilename=MirrorSync_Setup_0.0.2
SetupIconFile=D:\deepseek harness\MirrorSync\Assets\app.ico
UninstallDisplayIcon={app}\Assets\app.ico
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DisableProgramGroupPage=yes
VersionInfoVersion=0.0.2.0
VersionInfoCompany=ZYF
VersionInfoDescription=MirrorSync 安装程序
VersionInfoProductName=MirrorSync
VersionInfoProductVersion=0.0.2

[Languages]
Name: "chinese"; MessagesFile: "compiler:Default.isl"

; ========== 覆盖所有界面文字为中文 ==========
[CustomMessages]
; 安装向导
WelcomeLabel1=MirrorSync v0.0.2 安装向导
WelcomeLabel2=这将在您的计算机上安装 MirrorSync 双向同步工具。%n%n建议在继续之前关闭所有其他应用程序。
ClickNext=点击"下一步"继续，或点击"取消"退出安装。

; 许可协议
LicenseLabel1=许可协议
LicenseLabel2=请在继续安装之前阅读以下许可协议。
LicenseAccepted=我接受协议(&A)
LicenseNotAccepted=我不接受协议(&D)

; 选择安装目录
DirLabel1=选择安装位置
DirLabel2=MirrorSync 将安装到以下文件夹。%n%n要安装到其他文件夹，请点击"浏览"选择其他文件夹。
DirBrowseLabel=选择目标文件夹：
Browse=浏览(&B)...
DiskSpaceMBLabel=需要 %1 MB 可用磁盘空间。

; 选择附加任务
TasksLabel1=选择附加任务
TasksLabel2=请选择要执行的附加安装任务：
TaskGroupLabelAdditional=附加选项：
DesktopIcon=创建桌面快捷方式(&D)

; 准备安装
ReadyLabel1=准备开始安装
ReadyLabel2=安装程序即将在您的计算机上安装 MirrorSync。
ReadyMemoLabel=安装程序将执行以下操作：%n%1

; 安装中
PreparingDesc=安装程序正在准备安装 MirrorSync...
FinishedHeadingLabel=完成 MirrorSync 安装向导
FinishedLabel=MirrorSync 已成功安装到您的计算机上。%n%n点击"完成"关闭安装向导。
FinishedLabelNoIcons=MirrorSync 已成功安装到您的计算机上。%n%n点击"完成"关闭安装向导。
FinishedLabelIcons=MirrorSync 已成功安装到您的计算机上。%n%n可以在开始菜单中找到程序快捷方式。%n%n点击"完成"关闭安装向导。
ClickFinish=点击"完成"关闭安装向导。

; 安装后运行
LaunchProgram=安装完成后启动 MirrorSync(&L)

; 卸载
UninstallFullTitle=卸载 MirrorSync
UninstallFullLabel=安装程序将从您的计算机上卸载 MirrorSync。
UninstallProgressLabel=正在卸载，请稍候...
UninstallDeletedAll=已删除所有 MirrorSync 文件。
UninstallDeletedFiles=正在删除 MirrorSync 文件...
UninstallRestartRequired=需要重新启动计算机才能完成卸载。

; 错误
ErrorTitle=安装错误
ErrorCreatingDir=无法创建文件夹 "%1"
ErrorExtractingTempFiles=无法解压临时文件：%1
ErrorOpeningReadme=无法打开 README 文件。
ErrorRestartComputer=需要重新启动计算机才能完成安装。

; 路径相关
PathDirTitle=选择目标文件夹
PathDirDescription=选择 MirrorSync 的安装文件夹。
PathProgramGroupTitle=选择开始菜单文件夹
PathProgramGroupDescription=选择要放置程序快捷方式的开始菜单文件夹。

; 安装信息
InfoTitle=安装信息
InfoBeforeLabel=安装须知：
InfoAfterLabel=安装完成信息：

; 进度
PreparingInstall=正在准备安装...
Installing=正在安装...
Uninstalling=正在卸载...

; 权限
ErrorAdministratorRequired=需要管理员权限才能安装到此文件夹。%n%n请选择其他安装位置，或以管理员身份运行安装程序。

; 其他
Settings=设置
LaunchApplication=是否立即启动 MirrorSync？
LaunchApplicationHint=MirrorSync 将在后台运行，您可以随时通过系统托盘图标访问。

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加选项:"; Flags: checkedonce

[Files]
Source: "D:\deepseek harness\MirrorSync\publish\MirrorSync.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "D:\deepseek harness\MirrorSync\publish\Assets\about.png"; DestDir: "{app}\Assets"; Flags: ignoreversion
Source: "D:\deepseek harness\MirrorSync\publish\Assets\app.ico"; DestDir: "{app}\Assets"; Flags: ignoreversion

[Icons]
Name: "{group}\MirrorSync"; Filename: "{app}\MirrorSync.exe"; IconFilename: "{app}\Assets\app.ico"
Name: "{group}\卸载 MirrorSync"; Filename: "{uninstallexe}"
Name: "{autodesktop}\MirrorSync"; Filename: "{app}\MirrorSync.exe"; IconFilename: "{app}\Assets\app.ico"; Tasks: desktopicon

[Run]
Filename: "{app}\MirrorSync.exe"; Description: "启动 MirrorSync"; Flags: nowait postinstall skipifsilent
