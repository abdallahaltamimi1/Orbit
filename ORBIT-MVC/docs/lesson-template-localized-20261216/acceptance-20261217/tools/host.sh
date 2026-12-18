#!/usr/bin/env bash
# Isolated acceptance host: catalog ORBIT_LessonPrepAcceptance_20261217 only, https://localhost:5561, scripted model, credit-aware policy.
# usage: host.sh <scenario>   scenarios: flag-off | flag-on | renderer-missing | renderer-hang | renderer-fail | missing-en-on | missing-en-off
set -euo pipefail
E=/c/Projects/ORBIT-Verification/lessonprep-acceptance-20261217
LO='C:\Users\user\AppData\Local\Temp\orbit-libreoffice-eval-20261216\LibreOffice-extracted\program\soffice.com'
PI='C:\Projects\ORBIT-Verification\lessonprep-acceptance-20261217\tools\pdfinfo-bin\pdfinfo.exe'
TMP='C:\Projects\ORBIT-Verification\lessonprep-acceptance-20261217\tmp-render'
unset Orbit__DevelopmentDatabase || true
export ASPNETCORE_ENVIRONMENT=AreaMigrationTest DOTNET_ENVIRONMENT=AreaMigrationTest
export Orbit__AreaMigrationTest__Database=ORBIT_LessonPrepAcceptance_20261217
export 'Orbit__AreaMigrationTest__SqlInstance=(localdb)\ORBIT_LessonPrepAcceptance_20261217'
export ASPNETCORE_URLS=https://localhost:5561 Orbit__SecurityMail__EnableSmtp=false Orbit__Ai__Enabled=true
export Orbit__Ai__Verification__Enabled=true Orbit__Ai__Entitlement__CreditAware__Enabled=true Orbit__Ai__Chat__MessagesPerMinute=120
P=Orbit__TeacherStudio__PreparationTemplate
case "$1" in
  flag-off) ;;                                   # flag key absent: the production default
  flag-on|renderer-missing|renderer-hang|renderer-fail|missing-en-on)
    export ${P}__LocalizedExportEnabled=true ${P}__Renderer__PdfInfoPath="$PI" ${P}__Renderer__TemporaryDirectory="$TMP" ${P}__Renderer__TimeoutSeconds=90
    export ${P}__Renderer__SofficePath="$LO" ;;&
  renderer-missing) export ${P}__Renderer__SofficePath='C:\does-not-exist\soffice.com' ;;
  renderer-hang) export ${P}__Renderer__SofficePath="$(cygpath -w $E/tools/stubs/soffice-hang.cmd)" ${P}__Renderer__TimeoutSeconds=5 ;;
  renderer-fail) export ${P}__Renderer__SofficePath="$(cygpath -w $E/tools/stubs/soffice-fail.cmd)" ;;
  missing-en-on) export ${P}__Paths__en='C:\does-not-exist\lesson-preparation-en.docx' ;;
  missing-en-off) export ${P}__Paths__en='C:\does-not-exist\lesson-preparation-en.docx' ;;
  flag-on) ;;
  *) echo "unknown scenario $1"; exit 2 ;;
esac
env | grep -E '^(Orbit__|ASPNETCORE_)' | sort > "$E/logs/host-$1.env"
cd /c/Projects/ORBIT/ORBIT-MVC/Orbit.Web
exec dotnet "$E/host-bin/Orbit.Web.dll" > "$E/logs/host-$1.log" 2>&1
