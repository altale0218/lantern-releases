#requires -Version 7.0
param(
    [Parameter(Mandatory)][ValidatePattern('^(0|[1-9][0-9]{0,8})(\.(0|[1-9][0-9]{0,8})){2}$')][string]$Version,
    [Parameter(Mandatory)][ValidateSet('stable','beta')][string]$Channel,
    [Parameter(Mandatory)][string]$PackagesDirectory,
    [Parameter(Mandatory)][string]$NotesFile,
    [Parameter(Mandatory)][string]$Destination,
    [ValidateNotNullOrEmpty()][ValidateSet('github','gitee')][string[]]$Sources=@('github','gitee'),
    [switch]$AltStore,
    [string]$Python='python3'
)
$ErrorActionPreference='Stop'
$packages=(Resolve-Path -LiteralPath $PackagesDirectory).Path
$notes=[IO.File]::ReadAllText((Resolve-Path -LiteralPath $NotesFile).Path).Trim()
$notesCode=[regex]::Matches($notes,'\bversionCode[ \t]+[1-9][0-9]{0,8}\b')
if($notes.Length -gt 6000 -or $notesCode.Count -ne 1){throw 'Release notes must provide exactly one Android versionCode and fit the update view'}
$names=@('Lantern-Android.apk','Lantern-Windows.zip','SHA256SUMS.txt')
$checksums=@(Get-Content -LiteralPath (Join-Path $packages 'SHA256SUMS.txt') | Where-Object {$_ -match '\S'})
if($AltStore){
    if('github' -notin $Sources){throw 'AltStore requires a verified GitHub release'}
    $names+='Lantern-iOS.ipa'
}
if($checksums.Count -ne $names.Count-1){throw 'Expected one checksum per installation package'}
$assets=foreach($name in $names){
    $file=Get-Item -LiteralPath (Join-Path $packages $name)
    if($file.PSIsContainer -or $file.Length -le 0 -or $file.Length -gt 256MB -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)){
        throw "Invalid release asset $name"
    }
    $digest=(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    if($name -ne 'SHA256SUMS.txt' -and @($checksums -cmatch ('^'+$digest+'[ \t]+\*?'+[regex]::Escape($name)+'$')).Count -ne 1){
        throw "Release checksum mismatch for $name"
    }
    @{name=$name;size=$file.Length;digest="sha256:$digest"}
}
$origins=[ordered]@{
    github='https://github.com/altale0218/lantern-releases/releases/download/'
    gitee='https://gitee.com/altalatic/lantern-releases/releases/download/'
}
$output=[IO.Path]::GetFullPath($Destination)
$encoding=[Text.UTF8Encoding]::new($false)
if($AltStore){
    $ipa=Get-Item -LiteralPath (Join-Path $packages 'Lantern-iOS.ipa')
    $readInfo=@'
import json, plistlib, re, sys, zipfile
with zipfile.ZipFile(sys.argv[1]) as z:
    info, = [n for n in z.namelist() if re.fullmatch(r"Payload/[^/]+\.app/Info\.plist", n)]
    p = plistlib.loads(z.read(info))
    if set(p["UIDeviceFamily"]) != {1,2} or p["CFBundleSupportedPlatforms"] != ["iPhoneOS"]:
        raise ValueError("Expected a universal device package")
    if any(n.endswith((".mobileprovision", ".p12", ".pdb", ".key")) for n in z.namelist()):
        raise ValueError("Unexpected signing or debug material")
    print(json.dumps(dict(bundle=p["CFBundleIdentifier"], version=p["CFBundleShortVersionString"],
        build=p["CFBundleVersion"], minimum=p["MinimumOSVersion"],
        privacy={k:v for k,v in p.items() if k.endswith("UsageDescription")})))
'@
    $metadata=& $Python -c $readInfo $ipa.FullName
    if($LASTEXITCODE -ne 0){throw 'Unable to validate IPA metadata'}
    $info=$metadata|ConvertFrom-Json
    if($info.bundle -cne 'com.lantern.transfer' -or $info.version -cne $Version -or !$info.privacy.NSLocalNetworkUsageDescription){
        throw 'Apple package identity, version or local network disclosure mismatch'
    }
    $entry=[ordered]@{
        version=$Version;buildVersion=[string]$info.build;date=[DateTime]::UtcNow.ToString('yyyy-MM-dd')
        localizedDescription=$notes;downloadURL=$origins.github+"v$Version/Lantern-iOS.ipa"
        size=$ipa.Length;minOSVersion=$info.minimum;sha256=(Get-FileHash -LiteralPath $ipa.FullName).Hash.ToLowerInvariant()
    }
    foreach($provider in @('github','gitee')){
    if($provider -notin $Sources){continue}
    $china=$provider -eq 'gitee'
    $entry.downloadURL=$origins[$provider]+"v$Version/Lantern-iOS.ipa"
    $fileName=if($china){"altstore-cn-$Channel.json"}else{"altstore-$Channel.json"}
    $sourceFile=Join-Path $output $fileName
    $versions=@($entry)
    if(Test-Path -LiteralPath $sourceFile){
        $previous=(Get-Content -LiteralPath $sourceFile -Raw|ConvertFrom-Json).apps[0].versions
        if([version]$previous[0].version -gt [version]$Version){throw 'AltStore channel cannot move backward'}
        $versions+=@($previous|Where-Object version -ne $Version|Select-Object -First 5)
    }
    $channelName=if($Channel -eq 'beta'){'测试版'}else{'稳定版'}
    $source=[ordered]@{
        name="闪传 Lantern · $channelName";identifier="com.lantern.transfer.$Channel"
        apps=@([ordered]@{
            name='闪传 Lantern';bundleIdentifier=$info.bundle;developerName='Lantern Contributors'
            localizedDescription='同一网络，文件轻松互传。与 iPhone、iPad、Android 和 Windows 设备配对，发送加密消息和文件。'
            iconURL='https://raw.githubusercontent.com/altale0218/lantern-releases/main/src/Lantern.iOS/Assets.xcassets/AppIcon.appiconset/Lantern.png'
            tintColor='#00765C';category='utilities';versions=$versions
            appPermissions=@{entitlements=@();privacy=$info.privacy}
        })
        news=@()
    }
    if($china){
        $label=if($Channel -eq 'beta'){'国内测试源'}else{'国内稳定源'}
        $source.name="闪传 Lantern · $label"
        $source.identifier="com.lantern.transfer.cn.$Channel"
        $source.apps[0].iconURL='https://raw.giteeusercontent.com/altalatic/lantern-releases/raw/main/src/Lantern.iOS/Assets.xcassets/AppIcon.appiconset/Lantern.png'
        $source.apps[0].subtitle='局域网文件互传 · Gitee 国内下载'
    }
    $null=New-Item -ItemType Directory -Path $output -Force
    [IO.File]::WriteAllText($sourceFile,($source|ConvertTo-Json -Depth 10)+[Environment]::NewLine,$encoding)
    }
}
foreach($source in $origins.Keys){
    if($source -notin $Sources){continue}
    $directory=(New-Item -ItemType Directory -Path (Join-Path $output $source) -Force).FullName
    $entry=[ordered]@{
        tag_name="v$Version"
        draft=$false
        prerelease=$Channel -eq 'beta'
        body=$notes
        assets=@(foreach($asset in $assets){
            if($asset.name -eq 'Lantern-iOS.ipa'){continue}
            [ordered]@{name=$asset.name;size=$asset.size;digest=$asset.digest;browser_download_url=$origins[$source]+"v$Version/"+$asset.name}
        })
    }
    $catalog=Join-Path $directory "$Channel.json"
    if(Test-Path -LiteralPath $catalog){
        $previous=@(Get-Content -LiteralPath $catalog -Raw | ConvertFrom-Json)
        if($previous.Count -gt 1 -or ($previous.Count -eq 1 -and [version]$previous[0].tag_name.TrimStart('v') -gt [version]$Version)){
            throw 'A channel cannot move backward'
        }
    }
    [IO.File]::WriteAllText($catalog,(ConvertTo-Json -InputObject @($entry) -Depth 6)+[Environment]::NewLine,$encoding)
    $otherChannel=if($Channel -eq 'beta'){'stable'}else{'beta'}
    $other=Join-Path $directory "$otherChannel.json"
    if(!(Test-Path -LiteralPath $other)){[IO.File]::WriteAllText($other,'[]'+[Environment]::NewLine,$encoding)}
    Write-Output "$source $Channel catalog generated for v$Version"
}
