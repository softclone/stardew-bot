# Hot-reload script for FarmBot
# Run after making changes: .\hotreload.ps1

$gamePath = "C:\Program Files (x86)\Steam\steamapps\common\Stardew Valley"
$modPath = "$gamePath\Mods\FarmBot"
$projPath = "C:\Users\user\.openclaw\workspace\stardew-bot\my-bot\FarmBot"

Write-Host "Building FarmBot..." -ForegroundColor Cyan
$env:StardewValleyPath = $gamePath
dotnet build "$projPath\FarmBot.csproj" -p:EnableModDeploy=false -v quiet

if ($LASTEXITCODE -ne 0) {
    Write-Host "Build failed!" -ForegroundColor Red
    exit 1
}

Write-Host "Deploying..." -ForegroundColor Cyan
Copy-Item "$projPath\bin\Debug\net6.0\FarmBot.dll" "$modPath\FarmBot.dll" -Force
Copy-Item "$projPath\manifest.json" "$modPath\manifest.json" -Force

Write-Host "Done! In SMAPI console type: reload FarmBot" -ForegroundColor Green
