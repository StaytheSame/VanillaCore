param([string]$U3DS='C:\Program Files (x86)\Steam\steamapps\common\U3DS',[string]$Destination="$PSScriptRoot\..\Modules\VanillaCore")
$ErrorActionPreference='Stop'
if (!(Test-Path -LiteralPath "$U3DS\Unturned_Data\Managed\Assembly-CSharp.dll")) { throw "U3DS not found: $U3DS" }
dotnet build "$PSScriptRoot\VanillaCore.sln" -c Release "-p:U3DS=$U3DS" --nologo
if ($LASTEXITCODE) {throw "Build failed"}
New-Item $Destination -ItemType Directory -Force | Out-Null
foreach ($name in 'Core','Bans','Demolition','Decay','Guard') {
    Copy-Item -LiteralPath "$PSScriptRoot\$name\bin\Release\netstandard2.1\VanillaCore.$name.dll" -Destination $Destination -Force
}
Copy-Item -LiteralPath "$PSScriptRoot\VanillaCore.module" -Destination $Destination -Force
