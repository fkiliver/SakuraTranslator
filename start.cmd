@echo off
setlocal
set "SAKURA_TRANSLATOR_ROOT=%~dp0."
if not exist "%~dp0..\RPGMaker_LLM_Translator\studio_main.py" (
    echo Place the matching RPGMaker_LLM_Translator checkout next to this repository.
    echo See docs/studio.md for the native studio.
    pause
    exit /b 1
)
call "%~dp0..\RPGMaker_LLM_Translator\start.cmd" %*
exit /b %errorlevel%
