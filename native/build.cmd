@echo off
setlocal EnableExtensions
pushd "%~dp0.." || exit /b 1
rem Optional developer rebuild. The WPF project ships the resulting x64 CPU worker.
if not defined VSCMD_VER (
  for /f "tokens=*" %%v in ('"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath') do call "%%v\VC\Auxiliary\Build\vcvars64.bat"
)
where cl.exe >nul 2>&1 || exit /b 1
set "SRC=.local\cv500src"
set "BUILD=.local\cv500build"
if not exist "%SRC%\CMakeLists.txt" (
  git clone -q --depth 1 --branch 5.0.0 https://github.com/opencv/opencv.git "%SRC%" || exit /b 1
)
for /f %%r in ('git -C "%SRC%" rev-parse HEAD') do set "CV_REV=%%r"
if /I not "%CV_REV%"=="40738fb16ceddb5fb3fea747585f7ce6abb0605b" exit /b 1
if /I "%~1"=="--link-only" goto link
cmake -S "%SRC%" -B "%BUILD%" -G Ninja -DCMAKE_BUILD_TYPE=Release ^
 -DBUILD_LIST=core,imgproc,imgcodecs -DBUILD_SHARED_LIBS=OFF -DBUILD_WITH_STATIC_CRT=ON -DCMAKE_CXX_STANDARD=17 ^
 -DBUILD_TESTS=OFF -DBUILD_PERF_TESTS=OFF -DBUILD_EXAMPLES=OFF -DBUILD_opencv_apps=OFF ^
 -DBUILD_JAVA=OFF -DBUILD_opencv_python3=OFF -DBUILD_opencv_python2=OFF -DBUILD_opencv_python_bindings_generator=OFF ^
 -DWITH_IPP=OFF -DWITH_OPENCL=OFF -DWITH_ITT=OFF -DWITH_PROTOBUF=OFF -DWITH_OPENEXR=OFF ^
 -DWITH_JPEG=OFF -DWITH_PNG=ON -DBUILD_PNG=ON -DWITH_SPNG=OFF -DWITH_JASPER=OFF -DWITH_AVIF=OFF -DWITH_JPEGXL=OFF ^
 -DWITH_TIFF=OFF -DWITH_WEBP=OFF -DWITH_OPENJPEG=OFF -DWITH_FFMPEG=OFF -DWITH_UNIFONT=OFF ^
 -DWITH_MSMF=OFF -DWITH_DSHOW=OFF -DWITH_VTK=OFF -DWITH_OBSENSOR=OFF -DWITH_ADE=OFF ^
 -DWITH_EIGEN=OFF -DWITH_LAPACK=ON -DBUILD_CLAPACK=ON -DWITH_WIN32UI=OFF -DCPU_DISPATCH= -DCPU_BASELINE=SSE2 ^
 -DCMAKE_POLICY_VERSION_MINIMUM=3.5 || exit /b 1
cmake --build "%BUILD%" --target opencv_imgcodecs --parallel 4 || exit /b 1
if /I "%~1"=="--opencv-only" exit /b 0
:link
if not exist "native\win-x64" mkdir "native\win-x64"
cl /nologo /EHsc /utf-8 /std:c++17 /MT /O2 /Gy /W4 /DNDEBUG /I"%BUILD%" /I"%SRC%\modules\core\include" /I"%SRC%\modules\imgproc\include" /I"%SRC%\modules\geometry\include" /I"%SRC%\modules\flann\include" ^
 native\worker.cpp /Fo"%BUILD%\worker.obj" /Fe"native\win-x64\MyMuse.Inspect.exe" ^
 /link /OPT:REF /OPT:ICF /INCREMENTAL:NO /BREPRO /LIBPATH:"%BUILD%\lib" /LIBPATH:"%BUILD%\3rdparty\lib" opencv_imgproc500.lib opencv_geometry500.lib opencv_flann500.lib opencv_core500.lib libclapack.lib zlib.lib user32.lib advapi32.lib ole32.lib || exit /b 1
powershell.exe -NoProfile -NonInteractive -Command "$ErrorActionPreference='Stop';$hash=[Security.Cryptography.SHA256]::Create().ComputeHash([IO.File]::ReadAllBytes('native\win-x64\MyMuse.Inspect.exe'));[IO.File]::WriteAllText('native\worker.sha256',[BitConverter]::ToString($hash).Replace('-','')+[Environment]::NewLine)" || exit /b 1
popd
exit /b 0
