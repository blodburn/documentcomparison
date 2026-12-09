param([string]$OutputDirectory = (Join-Path $PSScriptRoot "../.build/ocr-models"))
$ErrorActionPreference = "Stop"
$revision = "65727574dfcd264acbb0c3e07860e4e9e9b22185"
$files = @{
    "eng.traineddata" = "bbef4675053b5b468cdb477053e28b1c698ba08e"
    "kor.traineddata" = "60986d44497689f3abace0b148199476d93292e1"
    "LICENSE" = "d645695673349e3947e8e5ae42332d0ac3164cd7"
}
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
foreach ($entry in $files.GetEnumerator()) {
    $file = Join-Path $OutputDirectory $entry.Key
    if (Test-Path -LiteralPath $file) {
        $actual = (git hash-object -- $file).Trim()
        if ($LASTEXITCODE -eq 0 -and $actual -eq $entry.Value) { continue }
    }
    $temporary = "$file.download"
    try {
        Invoke-WebRequest -Uri "https://raw.githubusercontent.com/tesseract-ocr/tessdata_fast/$revision/$($entry.Key)" -OutFile $temporary
        $actual = (git hash-object -- $temporary).Trim()
        if ($LASTEXITCODE -ne 0 -or $actual -ne $entry.Value) { throw "OCR asset hash mismatch: $($entry.Key)" }
        Move-Item -LiteralPath $temporary -Destination $file -Force
    }
    finally { if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary -Force } }
}
Write-Host "Verified pinned Korean and English OCR language models."
