Unicode True
!include "MUI2.nsh"
!define PRODUCT "RuneterraVault"
!define VERSION "1.0.1"
Name "${PRODUCT}"
OutFile "..\..\dist\RuneterraVault-Setup-1.0.1.exe"
InstallDir "$LOCALAPPDATA\Programs\RuneterraVault"
RequestExecutionLevel user
SetCompressor /SOLID lzma
!define MUI_ICON "..\..\assets\RuneterraVault.ico"
!define MUI_UNICON "..\..\assets\RuneterraVault.ico"
!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TITLE "安装 RuneterraVault"
!define MUI_WELCOMEPAGE_TEXT "符文藏馆 RuneterraVault (${VERSION}) — 英雄联盟数据提取与语音转文字桌面工作台。$\r$\n$\r$\n安装程序将部署自包含运行环境，个人配置与语音备注独立保存在本地应用数据目录。"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\RuneterraVault.exe"
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "SimpChinese"
VIProductVersion "1.0.1.0"
VIAddVersionKey /LANG=2052 "ProductName" "RuneterraVault"
VIAddVersionKey /LANG=2052 "FileDescription" "符文藏馆 RuneterraVault 安装程序"
VIAddVersionKey /LANG=2052 "FileVersion" "1.0.1"
VIAddVersionKey /LANG=2052 "ProductVersion" "1.0.1"
VIAddVersionKey /LANG=2052 "CompanyName" "符文藏馆 RuneterraVault"
VIAddVersionKey /LANG=2052 "LegalCopyright" "Copyright (c) 2026 RuneterraVault"

Section "RuneterraVault 主程序（必选）" SecCore
  SectionIn RO
  SetShellVarContext current
  SetOutPath "$INSTDIR"
  File /r "..\..\dist\publish\win-x64\*.*"
  File "..\..\LICENSE"
  File /oname=THIRD_PARTY_NOTICES.md "..\..\THIRD_PARTY_NOTICES.md"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\RuneterraVault" "DisplayName" "RuneterraVault"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\RuneterraVault" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\RuneterraVault" "Publisher" "符文藏馆 RuneterraVault"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\RuneterraVault" "DisplayIcon" "$INSTDIR\RuneterraVault.exe,0"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\RuneterraVault" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  System::Call 'shell32::SHChangeNotify(i 0x08000000, i 0, p 0, p 0)'
SectionEnd

Section "创建桌面快捷方式" SecDesktop
  SetShellVarContext current
  CreateShortcut "$DESKTOP\RuneterraVault.lnk" "$INSTDIR\RuneterraVault.exe" "" "$INSTDIR\RuneterraVault.exe" 0
SectionEnd

Section "创建开始菜单快捷方式" SecStartMenu
  SetShellVarContext current
  CreateDirectory "$SMPROGRAMS\RuneterraVault"
  CreateShortcut "$SMPROGRAMS\RuneterraVault\RuneterraVault.lnk" "$INSTDIR\RuneterraVault.exe" "" "$INSTDIR\RuneterraVault.exe" 0
  CreateShortcut "$SMPROGRAMS\RuneterraVault\卸载 RuneterraVault.lnk" "$INSTDIR\Uninstall.exe" "" "$INSTDIR\Uninstall.exe" 0
SectionEnd

!insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${SecCore} "安装 RuneterraVault 桌面客户端主程序、模块与卸载程序（必选）。"
  !insertmacro MUI_DESCRIPTION_TEXT ${SecDesktop} "在桌面创建 RuneterraVault 快捷方式。"
  !insertmacro MUI_DESCRIPTION_TEXT ${SecStartMenu} "在开始菜单创建 RuneterraVault 快捷方式与卸载入口。"
!insertmacro MUI_FUNCTION_DESCRIPTION_END

Section "Uninstall"
  SetShellVarContext current
  Delete "$DESKTOP\RuneterraVault.lnk"
  Delete "$SMPROGRAMS\RuneterraVault\RuneterraVault.lnk"
  Delete "$SMPROGRAMS\RuneterraVault\卸载 RuneterraVault.lnk"
  RMDir "$SMPROGRAMS\RuneterraVault"
  RMDir /r "$INSTDIR"
  DeleteRegKey HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\RuneterraVault"
  System::Call 'shell32::SHChangeNotify(i 0x08000000, i 0, p 0, p 0)'
SectionEnd
