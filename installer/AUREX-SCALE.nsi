; ملف تنصيب AUREX SCALE
Unicode true
!include MUI2.nsh
!include LogicLib.nsh
!include WinVer.nsh
!include x64.nsh
!ifndef VERSION
  !define VERSION "1.0.0"
!endif
!ifndef FILES
  !define FILES "..\out"
!endif
!define NAME "AUREX SCALE"
!define EXE "AUREX-SCALE.exe"
!define KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\AUREX SCALE"
Name "${NAME}"
OutFile "..\AUREX-SCALE-Setup.exe"
InstallDir "$PROGRAMFILES64\AUREX SCALE"
InstallDirRegKey HKLM "Software\AUREX SCALE" "Dir"
RequestExecutionLevel admin
SetCompressor /SOLID lzma
ManifestDPIAware true
ManifestSupportedOS all
BrandingText "AUREX SCALE ${VERSION}"
VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "${NAME}"
VIAddVersionKey "FileDescription" "تنصيب AUREX SCALE"
VIAddVersionKey "CompanyName" "IT-OSAMA ZIDAN"
VIAddVersionKey "LegalCopyright" "IT-OSAMA ZIDAN 2026"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "ProductVersion" "${VERSION}"

!define MUI_ICON "..\src\app.ico"
!define MUI_UNICON "..\src\app.ico"
!define MUI_ABORTWARNING
!define MUI_HEADERIMAGE
!define MUI_HEADERIMAGE_BITMAP "head.bmp"
!define MUI_HEADERIMAGE_BITMAP_RTL "head.bmp"
!define MUI_WELCOMEFINISHPAGE_BITMAP "side.bmp"
!define MUI_UNWELCOMEFINISHPAGE_BITMAP "side.bmp"
!define MUI_WELCOMEPAGE_TITLE "أهلاً بك في تنصيب AUREX SCALE"
!define MUI_WELCOMEPAGE_TEXT "برنامج الموازين: أصناف كل ميزان، وأسعاره، وباركوده، وترحيله من شاشة وحدة.$\r$\n$\r$\nإذا عندك نسخة قديمة مفتوحة، سكّرها أول. أصنافك وموازينك بتضل زي ما هي.$\r$\n$\r$\nأول ما يفتح البرنامج بيطلب كلمة المرور الأصلية من صاحبه.$\r$\n$\r$\nاضغط $\"التالي$\" عشان تكمّل."
!define MUI_FINISHPAGE_TITLE "خلص التنصيب"
!define MUI_FINISHPAGE_TEXT "البرنامج صار على جهازك، وأيقونته على سطح المكتب."
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_TEXT "افتح AUREX SCALE هلأ"
!define MUI_FINISHPAGE_RUN_FUNCTION RunApp
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "Arabic"
MiscButtonText "رجوع" "التالي (Next)" "إلغاء" "إنهاء"

; started through Explorer so the program runs as the person and not as administrator
Function RunApp
  Exec '"$WINDIR\explorer.exe" "$INSTDIR\${EXE}"'
FunctionEnd

Function .onInit
  ${IfNot} ${AtLeastWin10}
    MessageBox MB_OK|MB_ICONSTOP "البرنامج بده ويندوز 10 أو 11." /SD IDOK
    Abort
  ${EndIf}
  ReadRegDWORD $0 HKLM "SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" "Release"
  ${If} $0 < 461808
    MessageBox MB_OK|MB_ICONSTOP "البرنامج بده .NET Framework 4.7.2 أو أحدث. حدّث ويندوز وجرّب مرة تانية." /SD IDOK
    Abort
  ${EndIf}
  ${If} ${RunningX64}
    SetRegView 64
  ${EndIf}
FunctionEnd

Section
  SetShellVarContext all
  nsExec::Exec 'taskkill /IM ${EXE} /F'
  Pop $0
  Sleep 800
  SetOutPath "$INSTDIR"
  File /r "${FILES}\*"
  CreateShortCut "$DESKTOP\${NAME}.lnk" "$INSTDIR\${EXE}" "" "$INSTDIR\${EXE}" 0
  CreateDirectory "$SMPROGRAMS\${NAME}"
  CreateShortCut "$SMPROGRAMS\${NAME}\${NAME}.lnk" "$INSTDIR\${EXE}" "" "$INSTDIR\${EXE}" 0
  CreateShortCut "$SMPROGRAMS\${NAME}\إزالة ${NAME}.lnk" "$INSTDIR\Uninstall.exe"
  ; the scale dials the computer when it sends its items: only this program, only from the local network
  nsExec::Exec 'netsh advfirewall firewall delete rule name="${NAME}"'
  Pop $0
  nsExec::Exec 'netsh advfirewall firewall add rule name="${NAME}" dir=in action=allow program="$INSTDIR\${EXE}" protocol=TCP remoteip=localsubnet enable=yes'
  Pop $0
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  WriteRegStr HKLM "Software\AUREX SCALE" "Dir" "$INSTDIR"
  WriteRegStr HKLM "${KEY}" "DisplayName" "${NAME}"
  WriteRegStr HKLM "${KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKLM "${KEY}" "Publisher" "IT-OSAMA ZIDAN"
  WriteRegStr HKLM "${KEY}" "DisplayIcon" "$INSTDIR\${EXE}"
  WriteRegStr HKLM "${KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "${KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKLM "${KEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKLM "${KEY}" "NoModify" 1
  WriteRegDWORD HKLM "${KEY}" "NoRepair" 1
  SectionGetSize 0 $0
  WriteRegDWORD HKLM "${KEY}" "EstimatedSize" $0
SectionEnd

Function un.onInit
  ${If} ${RunningX64}
    SetRegView 64
  ${EndIf}
FunctionEnd

; the items and settings in the person's own folder are kept
Section Uninstall
  SetShellVarContext all
  nsExec::Exec 'taskkill /IM ${EXE} /F'
  Pop $0
  Sleep 800
  nsExec::Exec 'netsh advfirewall firewall delete rule name="${NAME}"'
  Pop $0
  Delete "$DESKTOP\${NAME}.lnk"
  RMDir /r "$SMPROGRAMS\${NAME}"
  Delete "$INSTDIR\${EXE}"
  Delete "$INSTDIR\${EXE}.config"
  Delete "$INSTDIR\Microsoft.Web.WebView2.*"
  Delete "$INSTDIR\WebView2Loader.dll"
  RMDir /r "$INSTDIR\runtimes"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  DeleteRegKey HKLM "${KEY}"
  DeleteRegKey HKLM "Software\AUREX SCALE"
SectionEnd
