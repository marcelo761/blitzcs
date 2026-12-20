@echo off
rem Builds blitzvk.dll, the Vulkan provider's native library, on Windows x64.
rem Needs the Visual Studio C++ build tools, the LunarG Vulkan SDK (VULKAN_SDK: headers and shaderc), Python 3,
rem and the SDL3 and SDL3_ttf "devel-VC" packages. Usage:
rem   build-windows.cmd <output dir> <SDL3 devel dir> <SDL3_ttf devel dir>
setlocal
if "%~3"=="" (echo Usage: %~nx0 output-dir sdl3-devel-dir sdl3-ttf-devel-dir & exit /b 2)
if not defined VULKAN_SDK (echo VULKAN_SDK is not set. Install the LunarG Vulkan SDK. & exit /b 1)
set "OUT=%~f1"
set "SDL=%~f2"
set "TTF=%~f3"
set "HERE=%~dp0"
if not defined VCINSTALLDIR (
    for /f "usebackq delims=" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do call "%%i\VC\Auxiliary\Build\vcvars64.bat" >nul
)
if not exist "%OUT%" mkdir "%OUT%"
pushd "%HERE%" || exit /b 1
python compile.py "%OUT%\shaders.h" || (popd & exit /b 1)
popd
pushd "%OUT%" || exit /b 1
cl /nologo /std:c++17 /O2 /EHsc /W3 /utf-8 /I"%SDL%\include" /I"%VULKAN_SDK%\Include" /I"%OUT%" /LD "%HERE%gpu.cpp" /Fe:blitzvk.dll ^
    /link /DEF:"%HERE%blitzvk.def" "%SDL%\lib\x64\SDL3.lib" "%TTF%\lib\x64\SDL3_ttf.lib" || (popd & exit /b 1)
copy /y "%TTF%\lib\x64\SDL3_ttf.dll" . >nul
popd
echo Built "%OUT%\blitzvk.dll"
