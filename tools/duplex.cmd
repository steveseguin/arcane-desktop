@echo off
setlocal
call "%~1\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 exit /b 1
cl.exe /nologo /std:c++20 /permissive- /EHsc /MT /O2 /wd4068 /DNDEBUG /DNOMINMAX /DWEBRTC_WIN /DWIN32_LEAN_AND_MEAN /D_WIN32_WINNT=0x0A00 ^
  /I"webrtc\include" /I"webrtc\include\third_party\abseil-cpp" /LD "..\..\speech\duplex.cpp" /Foduplex.obj ^
  /link /out:duplex.dll /opt:ref /opt:icf /Brepro webrtc\release\webrtc.lib winmm.lib ws2_32.lib secur32.lib dmoguids.lib msdmo.lib strmiids.lib iphlpapi.lib crypt32.lib wmcodecdspuuid.lib ole32.lib advapi32.lib user32.lib shell32.lib
exit /b %errorlevel%
