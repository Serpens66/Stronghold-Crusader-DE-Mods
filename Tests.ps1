# Single entry point. Forward argv without evaluating any scenario text.
$python = 'D:\CDesktopLink\Portable\Python\WinPy64\python\python.exe'
if (!(Test-Path -LiteralPath $python)) { $python = (Get-Command python.exe -ErrorAction Stop).Source }
& $python -B -X utf8 (Join-Path $PSScriptRoot 'Shared/Tools/Automation/tests_cli.py') @args
exit $LASTEXITCODE
