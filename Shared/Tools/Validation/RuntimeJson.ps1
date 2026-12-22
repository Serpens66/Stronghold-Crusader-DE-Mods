# Match the shared preflight: the two lookups observe the game's own parser.
# Other uses, even in the same file, remain errors.
function Assert-RuntimeJsonSource([string]$Path, [string]$Text, [string]$ApiRoot) {
    $pattern = 'System\.Web\.Extensions|JavaScriptSerializer|System\.Text\.Json|Newtonsoft\.Json|DataContractJsonSerializer|JsonUtility|System\.Runtime\.Serialization\.Json'
    if ($Text -notmatch $pattern) { return }
    $binding = Join-Path $ApiRoot 'src\Units\Identity\UnitVariantLordFiles.cs'
    $allowed = @(
        'var target = AccessTools.Method(AccessTools.TypeByName("UnityEngine.JsonUtility"), "FromJson", new[] { typeof(string), typeof(Type) })'
        '?? throw new InvalidOperationException("JsonUtility.FromJson(string, Type) not found.");'
    )
    $number = 0
    foreach ($line in ($Text -split '\r?\n')) {
        $number++
        if ($line -notmatch $pattern -or $line -match '^\s*//') { continue }
        if ($Path -eq $binding -and $allowed -ccontains $line.Trim()) { continue }
        throw "Forbidden runtime JSON dependency: $Path at line $number"
    }
}
