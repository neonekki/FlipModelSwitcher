param(
    [Parameter(Mandatory = $true)][string]$PublishDir
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $PublishDir).Path

# Keep a single UI language: en-US. WinUI ships every culture twice (xbf + mui).
Get-ChildItem -LiteralPath $root -Directory |
    Where-Object { $_.Name -ne 'en-us' -and $_.Name -match '^[a-z][a-z][a-z]?-[A-Za-z]' } |
    Remove-Item -Recurse -Force

# Any stray resource strings outside en-us.
Get-ChildItem -LiteralPath $root -Recurse -File -Filter *.mui |
    Where-Object { $_.Directory.Name -ne 'en-us' } |
    Remove-Item -Force

# Debug-only artifacts.
Get-ChildItem -LiteralPath $root -File -Filter *.pdb | Remove-Item -Force
foreach ($name in @('createdump.exe', 'Microsoft.UI.Designer.dll')) {
    $path = Join-Path $root $name
    if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force }
}

# Safety net in case a future SDK update drags these back in.
$optional = @(
    'Microsoft.Windows.AI.*',
    'Microsoft.Windows.Internal.AI.*',
    'Microsoft.Windows.Search.*',
    'Microsoft.Windows.Widgets.*',
    'Microsoft.ML.*',
    'Microsoft.Asg.*',
    'DirectML.dll',
    'onnxruntime.dll'
)
foreach ($pattern in $optional) {
    Get-ChildItem -LiteralPath $root -File -Filter $pattern -ErrorAction SilentlyContinue |
        Remove-Item -Force
}
