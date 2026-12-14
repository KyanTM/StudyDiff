param([string]$Dotnet = "dotnet", [string]$Wix = "wix", [string]$Version = "1.2.0", [switch]$NoRestore)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/..").Path
$out = Join-Path $root "artifacts"
$publish = Join-Path $out "StudyDiff-win-x64"
$project = Join-Path $root "src/StudyDiff.Desktop/StudyDiff.Desktop.csproj"
$options = @()
if ($NoRestore) { $options += '--no-restore' }
& $Dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:DebugType=None -p:DebugSymbols=false -o $publish @options
if ($LASTEXITCODE) { throw "Publish failed" }
$licenses = Join-Path $publish 'Licenses'
New-Item -ItemType Directory -Force $licenses | Out-Null
Copy-Item "$root/docs/licenses/*.txt" $licenses
Copy-Item "$root/LICENSE" "$licenses/StudyDiff.txt"
Copy-Item "$root/src/StudyDiff.Desktop/Assets/Fonts/*LICENSE.txt" $licenses
$assets = Get-Content -Raw "$root/src/StudyDiff.Desktop/obj/project.assets.json" | ConvertFrom-Json
$packages = $assets.packageFolders.psobject.Properties.Name
$inventory = foreach ($library in $assets.libraries.psobject.Properties) {
    if ($library.Value.type -ne 'package') { continue }
    $folder = $packages | ForEach-Object {Join-Path $_ $library.Value.path} | Where-Object {Test-Path $_} | Select-Object -First 1
    if (!$folder) {throw "Missing package $($library.Name)"}
    $name = $library.Name -replace '/','-'
    $spec = Get-ChildItem -LiteralPath $folder -Filter '*.nuspec' | Select-Object -First 1
    [xml]$xml=Get-Content -Raw -LiteralPath $spec.FullName
    $license=$xml.package.metadata.license.InnerText
    if (!$license) {$license=$xml.package.metadata.licenseUrl}
    $files = Get-ChildItem $folder -Recurse -File | Where-Object { $_.Name -match '^(LICENSE|LICENCE|COPYING|NOTICE|ThirdPartyNotices)([._-].*)?$' }
    foreach ($file in $files) {
        $relative=[IO.Path]::GetRelativePath($folder,$file.FullName) -replace '[/\\]','_'
        Copy-Item -LiteralPath $file.FullName -Destination "$licenses/$name-$relative"
    }
    "$($library.Name)  $($xml.package.metadata.copyright)  $license  https://www.nuget.org/packages/$($library.Name)"
}
$inventory | Set-Content "$licenses/packages.txt"
$zip=Join-Path $out "StudyDiff-$Version-win-x64.zip"
[IO.Compression.ZipFile]::CreateFromDirectory($publish, "$zip.partial", [IO.Compression.CompressionLevel]::Optimal, $true)
Move-Item "$zip.partial" $zip -Force

# Build a per-user MSI with a stable component identity for each relative file.
$ns='http://wixtoolset.org/schemas/v4/wxs'
$xml = [Xml.XmlDocument]::new()
function Add-Node($parent, $tag, [hashtable]$attributes) {
    $node = $xml.CreateElement($tag,$ns)
    foreach ($key in $attributes.Keys){$node.SetAttribute($key,[string]$attributes[$key])}
    [void]$parent.AppendChild($node)
    return ,$node
}
$source=Add-Node $xml 'Wix' @{}
$package=Add-Node $source 'Package' @{Name='StudyDiff';Manufacturer='StudyDiff';Version=$Version;UpgradeCode='124B0197-38C2-4625-A537-F3F95E512098';Scope='perUser';InstallerVersion='500'}
[void](Add-Node $package 'MajorUpgrade' @{DowngradeErrorMessage='A newer StudyDiff version is installed.'})
[void](Add-Node $package 'MediaTemplate' @{EmbedCab='yes'})
$local=Add-Node $package 'StandardDirectory' @{Id='LocalAppDataFolder'}
$app=Add-Node $local 'Directory' @{Id='INSTALLFOLDER';Name='StudyDiff Desktop'}
$menu=Add-Node $package 'StandardDirectory' @{Id='ProgramMenuFolder'}
$feature=Add-Node $package 'Feature' @{Id='Product';Title='StudyDiff';Level='1'}
function Key-Id([string]$path){
    $bytes=[Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($path.ToLowerInvariant()))
    return 'K'+[Convert]::ToHexString($bytes).Substring(0,32)
}
function Harvest($parent,[string]$folder){
    foreach($d in Get-ChildItem -LiteralPath $folder -Directory){
        $id=Key-Id ([IO.Path]::GetRelativePath($publish,$d.FullName))
        $child=Add-Node $parent 'Directory' @{Id=$id;Name=$d.Name}
        Harvest $child $d.FullName
    }
    foreach($file in Get-ChildItem -LiteralPath $folder -File){
        $rel=[IO.Path]::GetRelativePath($publish,$file.FullName)
        $id=Key-Id $rel
        $guid=[Guid]::new($id.Substring(1)).ToString()
        $comp=Add-Node $parent 'Component' @{Id="C$id";Guid=$guid}
        [void](Add-Node $comp 'File' @{Id="F$id";Source=$file.FullName})
        [void](Add-Node $comp 'RegistryValue' @{Root='HKCU';Key='Software\StudyDiff\Components';Name=$id;Value='1';Type='integer';KeyPath='yes'})
        if ($rel -eq 'StudyDiff.exe') {
            [void](Add-Node $comp 'Shortcut' @{Id='StudyDiffStart';Directory='ProgramMenuFolder';Name='StudyDiff';Target='[INSTALLFOLDER]StudyDiff.exe';WorkingDirectory='INSTALLFOLDER'})
        }
        [void](Add-Node $feature 'ComponentRef' @{Id="C$id"})
    }
}
Harvest $app $publish
$wxs=Join-Path $out 'StudyDiff.wxs'
$xml.Save($wxs)
& $Wix build $wxs -arch x64 -o "$out/StudyDiff-$Version-x64.msi" -intermediateFolder "$out/wix-obj"
if($LASTEXITCODE){throw "Installer build failed"}
Get-FileHash $zip,"$out/StudyDiff-$Version-x64.msi" | ForEach-Object {"$($_.Hash)  $([IO.Path]::GetFileName($_.Path))"} | Set-Content "$out/SHA256SUMS.txt"

