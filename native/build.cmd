@echo off
setlocal EnableExtensions
pushd "%~dp0.." || exit /b 1
rem Optional developer rebuild. The WPF project ships the resulting x64 CPU worker.
if not defined VSCMD_VER (
  for /f "tokens=*" %%v in ('"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath') do call "%%v\VC\Auxiliary\Build\vcvars64.bat"
)
where cl.exe >nul 2>&1 || exit /b 1
set "SRC=.local\cv412src"
set "BUILD=.local\cv412build"
if not exist "%SRC%\CMakeLists.txt" (
  git clone -q --depth 1 --branch 4.12.0 https://github.com/opencv/opencv.git "%SRC%" || exit /b 1
)
for /f %%r in ('git -C "%SRC%" rev-parse HEAD') do set "CV_REV=%%r"
if /I not "%CV_REV%"=="49486f61fb25722cbcf586b7f4320921d46fb38e" exit /b 1
if /I "%~1"=="--link-only" goto link
cmake -S "%SRC%" -B "%BUILD%" -G Ninja -DCMAKE_BUILD_TYPE=Release ^
 -DBUILD_LIST=core,imgproc -DBUILD_SHARED_LIBS=OFF -DBUILD_WITH_STATIC_CRT=ON ^
 -DBUILD_TESTS=OFF -DBUILD_PERF_TESTS=OFF -DBUILD_EXAMPLES=OFF -DBUILD_opencv_apps=OFF ^
 -DBUILD_JAVA=OFF -DBUILD_opencv_python3=OFF -DBUILD_opencv_python2=OFF -DBUILD_opencv_python_bindings_generator=OFF ^
 -DWITH_IPP=OFF -DWITH_OPENCL=OFF -DWITH_ITT=OFF -DWITH_PROTOBUF=OFF -DWITH_OPENEXR=OFF ^
 -DWITH_JPEG=OFF -DWITH_PNG=OFF -DWITH_TIFF=OFF -DWITH_WEBP=OFF -DWITH_OPENJPEG=OFF -DWITH_FFMPEG=OFF ^
 -DWITH_MSMF=OFF -DWITH_DSHOW=OFF -DWITH_VTK=OFF -DWITH_OBSENSOR=OFF -DWITH_ADE=OFF ^
 -DWITH_EIGEN=OFF -DWITH_LAPACK=OFF -DWITH_WIN32UI=OFF -DCPU_DISPATCH= -DCPU_BASELINE=SSE2 ^
 -DCMAKE_POLICY_VERSION_MINIMUM=3.5 || exit /b 1
cmake --build "%BUILD%" --target opencv_imgproc --parallel 3 || exit /b 1
if /I "%~1"=="--opencv-only" exit /b 0
:link
if not exist "native\win-x64" mkdir "native\win-x64"
cl /nologo /EHsc /utf-8 /std:c++17 /MT /O2 /Gy /W4 /DNDEBUG /I"%BUILD%" /I"%SRC%\modules\core\include" /I"%SRC%\modules\imgproc\include" ^
 native\worker.cpp /Fo"%BUILD%\worker.obj" /Fe"native\win-x64\MyMuse.Inspect.exe" ^
 /link /OPT:REF /OPT:ICF /INCREMENTAL:NO /BREPRO /LIBPATH:"%BUILD%\lib" /LIBPATH:"%BUILD%\3rdparty\lib" opencv_imgproc4120.lib opencv_core4120.lib zlib.lib user32.lib advapi32.lib || exit /b 1
powershell.exe -NoProfile -NonInteractive -Command "$ErrorActionPreference='Stop';$hash=[Security.Cryptography.SHA256]::Create().ComputeHash([IO.File]::ReadAllBytes('native\win-x64\MyMuse.Inspect.exe'));[IO.File]::WriteAllText('native\worker.sha256',[BitConverter]::ToString($hash).Replace('-','')+[Environment]::NewLine)" || exit /b 1
popd
exit /b 0
