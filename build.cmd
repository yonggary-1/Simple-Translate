@echo off
rem Builds SimpleTranslate.exe with the C# compiler that ships with Windows.
cd /d "%~dp0"
if not exist ..\dist mkdir ..\dist
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /win32icon:app\icon.ico ^
  /out:..\dist\Simple-Translate.exe ^
  /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll /r:System.Web.Extensions.dll ^
  /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll ^
  app\*.cs
