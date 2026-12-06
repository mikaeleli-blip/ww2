#!/bin/sh
# Compiles the WW2.Sim sources with the headless tests and runs them. Needs mono (mcs + mono).
set -e
cd "$(dirname "$0")/.."
mkdir -p Temp
mcs -nologo -warn:4 -out:Temp/SimTests.exe Assets/Scripts/Sim/*.cs tests/SimTests.cs
mono Temp/SimTests.exe
