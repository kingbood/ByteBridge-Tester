Unicode true
!include "MUI2.nsh"
!include "x64.nsh"
Name "ByteBridge Hardware Tester"
OutFile "../out/ByteBridge-Setup.exe"
InstallDir "$LOCALAPPDATA\Programs\ByteBridgeTester"
RequestExecutionLevel user
SetCompressor /SOLID zlib
BrandingText "ByteBridge   •   1.0"
VIProductVersion "1.6.56.0"
VIAddVersionKey "ProductName" "ByteBridge Hardware Tester"
VIAddVersionKey "ProductVersion" "1.6.56"
VIAddVersionKey "FileDescription" "ByteBridge Hardware Tester Setup"
VIAddVersionKey "FileVersion" "1.6.56"
VIAddVersionKey "LegalCopyright" "ByteBridge"
!define MUI_ICON "../Tester/app.ico"
!define MUI_UNICON "../Tester/app.ico"
!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TITLE "Установка ByteBridge Hardware Tester"
!define MUI_WELCOMEPAGE_TEXT "Диагностика комплектующих для Windows 10 и 11 x64.$\r$\n$\r$\nПриложение установится в ваш профиль и зарегистрирует ссылки bytebridge://. Для интерфейса нужен Microsoft Edge WebView2 Runtime.$\r$\n$\r$\nДля датчиков программа установит службу ByteBridge Hardware и при необходимости скачает подписанный драйвер PawnIO. Подтвердите запрос Windows.$\r$\n$\r$\nЭто испытательная версия. Испытания на физических устройствах не завершены. Закройте предыдущую версию перед установкой."
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
Var hardwareSummary
!define MUI_FINISHPAGE_TEXT "$hardwareSummary"
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_TEXT "Открыть ByteBridge Hardware Tester"
!define MUI_FINISHPAGE_RUN_FUNCTION Launch
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "Russian"
Function .onInit
  System::Call 'kernel32::IsWow64Process(i -1, *i .r0)'
  StrCmp $0 1 +3
  MessageBox MB_ICONSTOP "Нужна 64-разрядная версия Windows."
  Abort
  StrCpy $INSTDIR "$LOCALAPPDATA\Programs\ByteBridgeTester"
FunctionEnd
Section
  SetShellVarContext current
  SetOutPath "$INSTDIR"
  Delete "$INSTDIR\ui\ByteBridge-Tour.mp4"
  !ifdef BB_WINDOWS_BUILD
    File /r "..\out\app\*"
  !else
    File /r "../out/app/*"
  !endif
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateShortcut "$SMPROGRAMS\ByteBridge Hardware Tester.lnk" "$INSTDIR\ByteBridge.exe" "" "$INSTDIR\BB-085.ico" 0
  CreateShortcut "$DESKTOP\ByteBridge Hardware Tester.lnk" "$INSTDIR\ByteBridge.exe" "" "$INSTDIR\BB-085.ico" 0
  WriteRegStr HKCU "Software\Classes\bytebridge" "" "URL:ByteBridge Hardware Tester"
  WriteRegStr HKCU "Software\Classes\bytebridge" "URL Protocol" ""
  WriteRegStr HKCU "Software\Classes\bytebridge\DefaultIcon" "" '"$INSTDIR\BB-085.ico",0'
  WriteRegStr HKCU "Software\Classes\bytebridge\shell\open\command" "" '"$INSTDIR\ByteBridge.exe" "%1"'
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\ByteBridgeTester" "DisplayName" "ByteBridge Hardware Tester"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\ByteBridgeTester" "DisplayVersion" "1.6.56"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\ByteBridgeTester" "Publisher" "ByteBridge"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\ByteBridgeTester" "DisplayIcon" "$INSTDIR\BB-085.ico"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\ByteBridgeTester" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  System::Call 'shell32::SHChangeNotify(i 0x08000000, i 0, p 0, p 0)'
  StrCpy $hardwareSummary "Тестер установлен. Служба ByteBridge Hardware и драйвер PawnIO работают."
  DetailPrint "Настройка службы ByteBridge Hardware и драйвера PawnIO…"
  ClearErrors
  ExecWait '"$INSTDIR\ByteBridge.exe" --configure-hardware' $0
  IfErrors hardwareFailed
  StrCmp $0 0 hardwareDone
  StrCmp $0 3010 hardwareRestart
  StrCmp $0 1223 hardwareCancelled
hardwareFailed:
  StrCpy $1 "Не удалось подключить все датчики. Проверьте подключение к интернету, службу ByteBridge Hardware и драйвер PawnIO."
  Goto hardwareNotice
hardwareCancelled:
  StrCpy $1 "Настройка датчиков отменена. Некоторые проверки будут недоступны."
  Goto hardwareNotice
hardwareRestart:
  StrCpy $1 "Для завершения установки драйвера PawnIO перезагрузите компьютер."
hardwareNotice:
  DetailPrint "$1"
  StrCpy $hardwareSummary "$1"
hardwareDone:
SectionEnd

Function Launch
  StrCpy $0 "$EXEFILE" 11
  StrCmp $0 "ByteBridge-" 0 ordinary
  StrCpy $0 "$EXEFILE" 5 11
  StrCmp $0 "Setup" ordinary
  Exec '"$INSTDIR\ByteBridge.exe" "$EXEFILE"'
  Return
ordinary:
  Exec '"$INSTDIR\ByteBridge.exe"'
FunctionEnd
Section "Uninstall"
  SetShellVarContext current
  ReadRegStr $0 HKCU "Software\Classes\bytebridge\shell\open\command" ""
  StrCmp $0 '"$INSTDIR\ByteBridge.exe" "%1"' 0 +2
  DeleteRegKey HKCU "Software\Classes\bytebridge"
  DeleteRegKey HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\ByteBridgeTester"
  Delete "$SMPROGRAMS\ByteBridge Hardware Tester.lnk"
  Delete "$DESKTOP\ByteBridge Hardware Tester.lnk"
  !ifdef BB_WINDOWS_BUILD
    !include "..\out\files.nsh"
  !else
    !include "../out/files.nsh"
  !endif
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
SectionEnd
