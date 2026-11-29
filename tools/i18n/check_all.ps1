# 全言語の訳ファイルを検証する: powershell -File tools\i18n\check_all.ps1
# 1) ソース（C# の L.T / L.F と XAML の表示の文字）から日本語の文言を抜き出す
# 2) 各言語の訳ファイルに、すべての文言がそろっているか・差し込み {0} や改行が合っているかを確かめる
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$keys = Join-Path $env:TEMP 'deskorbis_keys.json'
python -X utf8 (Join-Path $PSScriptRoot 'extract_keys.py') (Join-Path $root 'src\DeskOrbis') $keys
$failed = 0
$files = @(Get-ChildItem (Join-Path $root 'src\DeskOrbis\Localization\Languages\*.json'))
if ($files.Count -eq 0) { Write-Host 'No language files found.'; exit 1 }
$files | ForEach-Object {
  python -X utf8 (Join-Path $PSScriptRoot 'validate.py') $keys $_.FullName
  if ($LASTEXITCODE -ne 0) { $failed++ }
}
if ($failed) { Write-Host "$failed language file(s) have problems."; exit 1 } else { Write-Host 'All language files OK.' }
