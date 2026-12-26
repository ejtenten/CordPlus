function Invoke-ManagedTests([string]$Compiler, [hashtable]$Options, [string]$Staged) {
    $updates = $Options.UpdateTests
    & $Compiler /target:exe /out:build\UpdateTests.exe @updates tests\UpdateTests.cs
    if ($LASTEXITCODE) { throw 'Update test compilation failed.' }
    & .\build\UpdateTests.exe $Staged
    if ($LASTEXITCODE) { throw 'Update tests failed.' }

    $installer = $Options.Installer
    & $Compiler /target:exe /main:InstallerTests /define:CORDPLUS_TESTS /out:build\InstallerTests.exe @installer tests\InstallerTests.cs tests\BadgeTests.cs tests\BackgroundTests.cs
    if ($LASTEXITCODE) { throw 'Installer test compilation failed.' }
    & .\build\InstallerTests.exe $Staged
    if ($LASTEXITCODE) { throw 'Installer tests failed.' }
}

function Invoke-PluginTests([hashtable]$Tools, [string]$Phoenix, [string]$Phoenix101989, [string]$Phoenix102170) {
    $includes = $Tools.Includes
    $libraries = $Tools.Libraries
    & $Tools.Cpp /nologo /std:c++17 /W4 /WX /O2 /Ibuild @includes /Fobuild\background.obj /Febuild\background-test.exe tests\background.cpp /link @libraries d3d11.lib
    if ($LASTEXITCODE) { throw 'Background test compilation failed.' }
    & .\build\background-test.exe $Phoenix
    if ($LASTEXITCODE) { throw "Background rendering failed at line $LASTEXITCODE." }
    Write-Output 'OK  D3D11 WARP, stacked gradients, native banners, tiles, wallpaper behind settings and popups, state restoration'

    & $Tools.Cpp /nologo /std:c++17 /W4 /WX /O2 /DCP_101989 /Ibuild @includes /Fobuild\background-modern.obj /Febuild\background-modern.exe tests\background.cpp /link @libraries d3d11.lib
    if ($LASTEXITCODE) { throw 'Modern background test compilation failed.' }
    & .\build\background-modern.exe $Phoenix101989 101989
    if ($LASTEXITCODE) { throw "101989 WARP test failed at line $LASTEXITCODE." }
    & .\build\background-modern.exe $Phoenix102170 102170
    if ($LASTEXITCODE) { throw "102170 WARP test failed at line $LASTEXITCODE." }
    Write-Output 'OK  D3D11 WARP with 101989 and 102170 shaders and renderer offsets'

    New-Item -ItemType Directory -Force build\fixture | Out-Null
    & $Tools.Python tools\catalog.py tests\fixture build\fixture\catalog.inc
    if ($LASTEXITCODE) { throw 'Fixture catalog failed.' }
    $flags = @(
        '/nologo', '/utf-8', '/std:c++17', '/W4', '/WX', '/O2', '/Zl', '/Ibuild\fixture', '/Itests\fixture'
        '/Fobuild\manager.obj', '/Febuild\manager-test.exe'
    )
    & $Tools.Cpp @flags tests\manager.cpp /link /nodefaultlib /entry:main /subsystem:console
    if ($LASTEXITCODE) { throw 'Manager test compilation failed.' }
    & .\build\manager-test.exe
    if ($LASTEXITCODE) { throw "Manager lifecycle failed at line $LASTEXITCODE." }
    Write-Output 'OK  start, stop, page events, save failure, restore and idempotence'

    Invoke-PluginCompiler -Tools $Tools -Fixture
    Copy-Item build\settings.obj build\fixture\settings.obj -Force
    & $Tools.Python tests\catalog_test.py $Phoenix
    if ($LASTEXITCODE) { throw 'Catalog tests failed.' }
}

function Invoke-BuildTests([hashtable]$Tools, [hashtable]$Options, [string]$Staged, [string]$Phoenix, [string]$Phoenix101652, [string]$Phoenix101989, [string]$Phoenix102170) {
    Invoke-ManagedTests -Compiler $Tools.Compiler -Options $Options -Staged $Staged
    Invoke-PluginTests -Tools $Tools -Phoenix $Phoenix -Phoenix101989 $Phoenix101989 -Phoenix102170 $Phoenix102170

    $files = $Options.FileTests
    & $Tools.Compiler /target:exe /out:build\FileTests.exe @files tests\FileTests.cs
    if ($LASTEXITCODE) { throw 'Test compilation failed.' }
    & .\build\FileTests.exe $Phoenix $Tools.Python (Get-CurrentReference $Phoenix101652) $Phoenix101989 $Phoenix102170
    if ($LASTEXITCODE) { throw 'Tests failed.' }
    & $Tools.Compiler /target:exe /out:build\ProfileMigration.exe @files tests\ProfileMigration.cs
    if ($LASTEXITCODE) { throw 'Migration test compilation failed.' }
    & .\build\ProfileMigration.exe $Phoenix (Get-CurrentReference $Phoenix101652) $Phoenix101989 $Phoenix102170
    if ($LASTEXITCODE) { throw 'Profile migration failed.' }
    & $Tools.Python tests\latest_test.py $Phoenix101989
    if ($LASTEXITCODE) { throw 'Phoenix 101989 native tests failed.' }
    & $Tools.Python tests\latest_test.py $Phoenix102170 --102170
    if ($LASTEXITCODE) { throw 'Phoenix 102170 native tests failed.' }
}
