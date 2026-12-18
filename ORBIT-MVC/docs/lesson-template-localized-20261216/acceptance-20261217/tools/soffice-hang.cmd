@echo off
rem TEST STUB: simulates a hung renderer (sleeps 120 s) for the timeout test
ping -n 121 127.0.0.1 >nul
