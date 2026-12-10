# BuildingCosts release status

**Status:** code newer

- Release: [v1.0.122](https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/releases/tag/BuildingCosts/v1.0.122)
- Release commit: [3cbdd63](https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/commit/3cbdd63b43b29cc451df234b55c4acfa446a43f2)
- Current main commit: [0fd1c65](https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/commit/0fd1c654507697f62014dd18707ea5ac932fc050)

## Relevant changed files

- `BuildingCosts/build.bat`
- `BuildingCosts/tests/Program.cs`

## Diff

```diff
diff --git a/BuildingCosts/build.bat b/BuildingCosts/build.bat
index d11ce3df1..c9ba24eb6 100644
--- a/BuildingCosts/build.bat
+++ b/BuildingCosts/build.bat
@@ -40,6 +40,9 @@ if not "%ERRORLEVEL%"=="0" exit /b 1
 setlocal EnableExtensions EnableDelayedExpansion
 
 set "PROJECT_DIR=%~dp0"
+set "API_SHARED_DIR=%PROJECT_DIR%..\APIShared\BepInEx\plugins\APIShared_Serp"
+if defined SHCDE_BRANCH_API_PACKAGE set "API_SHARED_DIR=%SHCDE_BRANCH_API_PACKAGE%"
+if defined SHCDE_API_SHARED_DIR set "API_SHARED_DIR=%SHCDE_API_SHARED_DIR%"
 set "NO_INSTALL=0"
 if defined SHCDE_PREPARE_ONLY set "NO_INSTALL=%SHCDE_PREPARE_ONLY%"
 for %%A in (%*) do if /I "%%~A"=="/noinstall" set "NO_INSTALL=1"
@@ -112,8 +115,17 @@ echo.
 
 pushd "%PROJECT_DIR%"
 echo [%date% %time%] Compile projects
-"%MSBUILD%" BuildingCosts.csproj /p:Configuration=Debug /p:GameDir="%GAME_DIR%" /p:ExtenderDir="%EXTENDER_DIR%" %SHCDE_BRANCH_MSBUILD_API%
+"%MSBUILD%" BuildingCosts.csproj /p:Configuration=Debug /p:GameDir="%GAME_DIR%" /p:ExtenderDir="%EXTENDER_DIR%" /p:ApiSharedDir="%API_SHARED_DIR%"
 set "BUILD_EXIT_CODE=%ERRORLEVEL%"
+if "%BUILD_EXIT_CODE%"=="0" (
+  echo [%date% %time%] Compile BuildingCosts settings tests
+  "%MSBUILD%" tests\HumanCostSettings.Tests.csproj /p:Configuration=Release /p:ExtenderDir="%EXTENDER_DIR%" /nologo /verbosity:minimal
+  if errorlevel 1 set "BUILD_EXIT_CODE=1"
+)
+if "%BUILD_EXIT_CODE%"=="0" (
+  "%PROJECT_DIR%tests\bin\HumanCostSettings.Tests.exe" "%PROJECT_DIR%.." "%GAME_DIR%" "%API_SHARED_DIR%" "%EXTENDER_DIR%"
+  if errorlevel 1 set "BUILD_EXIT_CODE=1"
+)
 popd
 
 echo.

diff --git a/BuildingCosts/tests/Program.cs b/BuildingCosts/tests/Program.cs
index 7ad2c19fc..44328f12c 100644
--- a/BuildingCosts/tests/Program.cs
+++ b/BuildingCosts/tests/Program.cs
@@ -16,8 +16,11 @@ internal static class Program
         {
             string workspace = Path.GetFullPath(args.Length == 0 ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..") : args[0]);
             string game = args.Length > 1 ? args[1] : @"E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition";
-            string[] paths = { Path.Combine(workspace, "APIShared", "BepInEx", "plugins", "APIShared_Serp"),
-                Path.Combine(game, "BepInEx", "plugins", "000shcdese"), Path.Combine(game, "BepInEx", "core"),
+            string api = args.Length > 2 ? args[2] :
+                Path.Combine(workspace, "APIShared", "BepInEx", "plugins", "APIShared_Serp");
+            string extender = args.Length > 3 ? args[3] : Path.Combine(game, "BepInEx", "plugins", "000shcdese");
+            string[] paths = { api,
+                extender, Path.Combine(game, "BepInEx", "core"),
                 Path.Combine(game, "Stronghold Crusader Definitive Edition_Data", "Managed") };
             AppDomain.CurrentDomain.AssemblyResolve += (_, e) => {
                 string file = new AssemblyName(e.Name).Name + ".dll";
```
