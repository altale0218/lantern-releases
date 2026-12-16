param(
    [string]$InstallDirectory,[switch]$NoLaunch,[switch]$NonInteractive,[switch]$ForceClose,
    [string]$VerifiedPackage,[string]$ExpectedSha256,[string]$ExpectedVersion
)
$ErrorActionPreference='Stop'
$languageIndex=0
try {
    $settingsFile=Join-Path $env:LOCALAPPDATA 'Lantern/settings.json'
    if((Test-Path -LiteralPath $settingsFile) -and (Get-Item -LiteralPath $settingsFile).Length -lt 32768){
        $code=([IO.File]::ReadAllText($settingsFile)|ConvertFrom-Json).language
        $languageIndex=[Math]::Max(0,[Array]::IndexOf(@('zh-Hans','zh-Hant','en','ja','ko'),$code))
    }
} catch { $languageIndex=0 }
function Get-LanternText([int]$id,[string]$version,[string]$folder) {
    $labels=switch($id) {
        1475 { '更新清单包含绝对路径','更新清單包含絕對路徑','Update List Contains Absolute Path','アップデートリストには絶対パスが含まれます','업데이트 목록에 절대 경로 포함' }
        1476 { '更新文件超出安装目录','更新檔案超出安裝目錄','Updated File Exceeds Installation Directory','アップデートファイルがインストールディレクトリを超えています','업데이트 파일이 설치 디렉토리보다 크다' }
        1477 { '安装目录或文件不能是链接','安裝目錄或檔案不能是連結','Installation Directory or File Cannot Be a Link','インストールディレクトリまたはファイルはリンクになれません','설치 디렉토리 또는 파일이 링크일 수 없습니다' }
        1478 { 'Windows 更新参数不完整','Windows 更新引數不完整','Windows Update Parameters Are Incomplete','Windowsアップデートパラメータが不完全です','Windows 업데이트 매개변수 불완전' }
        1479 { 'Windows 安装包 SHA-256 校验失败','Windows 安裝包 SHA-256 校驗失敗','Windows Installer SHA-256 Check Failed','WindowsインストールパッケージのSHA-256チェックが失敗しました','Windows 설치 패키지 SHA-256 검증 실패' }
        1480 { 'Windows 更新临时目录已存在','Windows 更新臨時目錄已存在','Windows Update Temporary Directory Already Exists','Windowsアップデート一時ディレクトリが既に存在しています','Windows 업데이트 임시 디렉토리가 이미 존재합니다' }
        1481 { '更新包清单与主程序版本不匹配','更新包清單與主程式版本不匹配','Update Package List Does Not Match Main Program Version','アップデートパッケージリストとメインプログラムバージョンが一致していません','업데이트 패키지 목록과 주 프로그램 버전이 일치하지 않습니다' }
        1482 { '更新包与服务器版本不匹配','更新包與伺服器版本不匹配','Update Package Does Not Match Server Version','アップデートパッケージとサーバーのバージョンが一致していません','업데이트 패키지와 서버 버전이 일치하지 않습니다' }
        1483 { '更新包缺少主程序','更新包缺少主程式','Update Package Missing Main Program','アップデートパッケージにメインプログラムが含まれていません','업데이트 패키지에 주 프로그램이 없습니다' }
        1484 { '更新包校验失败：','更新包校驗失敗：','Update Package Verification Failed:','アップデートパッケージ検証失敗：','업데이트 패키지 검증 실패:' }
        1486 { '请指定原安装目录','請指定原安裝目錄','Please Specify Original Installation Directory','元のインストールディレクトリを指定してください','원래 설치 디렉토리를 지정해주세요' }
        1487 { '选择原 Lantern.exe 所在文件夹，保留开始菜单快捷方式的路径','選擇原 Lantern.exe 所在資料夾，保留開始選單快捷方式的路徑','Select the Folder Containing Original Lantern.exe, Retaining the Path for the Start Menu Shortcut','元のLantern.exeが存在するフォルダを選択してください、開始メニューのショートカットのパスも保持してください','원래 Lantern.exe가 있는 폴더를 선택하세요. 시작 메뉴 빠른 링크의 경로도 유지합니다' }
        1488 { '请选择含有原 Lantern.exe 的安装目录','請選擇含有原 Lantern.exe 的安裝目錄','Please Select an Installation Directory Containing Original Lantern.exe','元のLantern.exeを含むインストールディレクトリを選んでください','원래 Lantern.exe가 있는 설치 디렉토리를 선택해주세요' }
        1489 { '请先把新更新包解压到临时文件夹，再运行更新脚本；不要直接覆盖运行中的程序','請先把新更新包解壓到臨時資料夾，再執行更新指令碼；不要直接覆蓋執行中的程式','Please first unpack the new update package to a temporary folder, then run the update script; do not directly overwrite the running program','新しいアップデートパッケージを一時フォルダに展開し、その後アップデートスクリプトを実行してください。直接実行中のプログラムを上書きしないでください','새로운 업데이트 패키지를 임시 폴더에 압축을 풀고, 업데이트 스크립트를 실행해 주세요. 이미 실행 중인 프로그램을 직접 덮어쓰지 마세요' }
        1490 { '此更新版本没有高于已安装版本','此更新版本沒有高於已安裝版本','This update version is not higher than the already installed version','このアップデートバージョンは既にインストールされたバージョンよりも新しいものではありません','이 업데이트 버전은 이미 설치된 버전보다 높지 않습니다' }
        1491 { '已校验 Lantern {0}。确认更新后，请关闭闪传以原路径安装。设备密钥、设置和记录会保留。','已校驗 Lantern {0}。確認更新後，請關閉閃傳以原路徑安裝。裝置金鑰、設定和記錄會保留。','Lantern {0} has been verified. After confirming the update, please close Lantern and install it at the original path. Device key, settings, and records will be retained.','Lantern {0} が確認されました。アップデートを確認した後、Lantern を閉じて元のパスにインストールしてください。デバイスキー、設定、および記録は保持されます','Lantern {0}가 검증되었습니다. 업데이트를 확인한 후, Lantern을 원래 경로에 설치해 주세요. 장치 키, 설정 및 전송 기록은 보존됩니다.' }
        1492 { '安装闪传更新','安裝閃傳更新','Install Lantern Update','Lantern のアップデートをインストール','Lantern 업데이트 설치' }
        1493 { '程序正在运行，请先关闭 Lantern 后重试；未替换任何文件','程式正在執行，請先關閉 Lantern 後重試；未替換任何檔案','The program is running. Please close Lantern first and then retry; no files have been replaced','プログラムが実行中です。Lantern を閉じてから再試行してください；何らかのファイルを置き換えていません','프로그램이 실행 중입니다. Lantern을 닫고 다시 시도해 주세요. 아무 파일도 대체되지 않았습니다' }
        1494 { '请先结束传输并关闭闪传 Lantern，再点击「重试」。

将覆盖原目录：{1}
保留开始菜单路径、设备密钥、设置和记录。','請先結束傳輸並關閉閃傳 Lantern，再點選「重試」。

將覆蓋原目錄：{1}
保留開始選單路徑、裝置金鑰、設定和記錄。','Please first end the transfer and close Lantern, then click ''Retry''.

Will overwrite the original directory: {1}
Retain the start menu path, device key, settings, and records.','転送を終了し、Lantern を閉じてから「再試行」をクリックしてください。

元のディレクトリに上書きします：{1}
開始メニューのパス、デバイスキー、設定、および記録は保持されます','전송을 먼저 종료하고 Lantern을 닫은 후 「재시도」를 클릭하십시오.

원 경로에 덮어쓰기: {1}
시작 메뉴 경로, 장치 키, 설정 및 기록을 유지합니다' }
        1495 { '关闭程序后更新','關閉程式後更新','Update after closing the program','プログラムを閉じてからアップデート','프로그램을 종료한 후 업데이트' }
        1496 { '复制校验失败：','複製校驗失敗：','Copy verification failed:','コピー確認失敗：','복사 검증 실패:' }
        1497 { '已在原路径更新到 {0}：{1}；配对、设置与记录目录保留。','已在原路徑更新到 {0}：{1}；配對、設定與記錄目錄保留。','Lantern has been updated to {0}: {1}; pairing, settings, and records directory are retained.','Lantern が既存のパスに {0} までアップデートしました：{1}；ペアリング、設定と記録のディレクトリは保持されます','Lantern이 원 경로에 {0}까지 업데이트되었습니다: {1}; 장치 페어링, 설정 및 기록 폴더는 유지됩니다' }
        1270 { '更新未完成','更新未完成','Update Not Completed','更新未完了','업데이트가 완료되지 않았습니다' }
    }
    return ($labels[$languageIndex] -f $version,$folder)
}
Add-Type -AssemblyName System.Windows.Forms
$payloadRoot=[IO.Path]::GetFullPath($PSScriptRoot)
$stagingRoot=$null
function Below([string]$root,[string]$relative) {
    if([IO.Path]::IsPathRooted($relative)){throw (Get-LanternText 1475)}
    $full=[IO.Path]::GetFullPath((Join-Path $root $relative))
    if(-not $full.StartsWith($root.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)){throw (Get-LanternText 1476)}
    return $full
}
function Assert-NoLink([string]$file,[string]$root) {
    $current=$file
    while($current.Length -ge $root.Length) {
        if((Test-Path -LiteralPath $current) -and ((Get-Item -LiteralPath $current -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw (Get-LanternText 1477)}
        if($current -eq $root){break};$current=[IO.Path]::GetDirectoryName($current)
    }
}
try {
    if($VerifiedPackage) {
        if(!$InstallDirectory -or $ExpectedSha256 -notmatch '\A[0-9a-fA-F]{64}\z' -or $ExpectedVersion -notmatch '\A\d+\.\d+\.\d+\z'){
            throw (Get-LanternText 1478)
        }
        Add-Type -AssemblyName System.IO.Compression
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $package=[IO.File]::Open($VerifiedPackage,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
        try {
            if((Get-FileHash -InputStream $package -Algorithm SHA256).Hash -ne $ExpectedSha256){throw (Get-LanternText 1479)}
            $package.Position=0
            $tempRoot=[IO.Path]::GetFullPath([IO.Path]::GetTempPath())
            $stagePath=Below $tempRoot ('LanternUpdate-'+[Guid]::NewGuid().ToString('N'))
            if(Test-Path -LiteralPath $stagePath){throw (Get-LanternText 1480)}
            $null=[IO.Directory]::CreateDirectory($stagePath)
            $stagingRoot=$stagePath
            $payloadRoot=Join-Path $stagingRoot 'Lantern-Windows'
            $archive=New-Object IO.Compression.ZipArchive($package,[IO.Compression.ZipArchiveMode]::Read,$true)
            try{[IO.Compression.ZipFileExtensions]::ExtractToDirectory($archive,$stagingRoot)}
            finally{$archive.Dispose()}
        } finally{$package.Dispose()}
    }
    $manifest=Get-Content -LiteralPath (Join-Path $payloadRoot 'release-files.json') -Encoding UTF8 -Raw | ConvertFrom-Json
    $binaryVersion=([Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $payloadRoot 'Lantern.dll')).ProductVersion -split '\+')[0]
    if(-not $manifest.files -or $manifest.version -ne $binaryVersion){throw (Get-LanternText 1481)}
    if($VerifiedPackage -and $manifest.version -ne $ExpectedVersion){throw (Get-LanternText 1482)}
    $entries=@($manifest.files)
    if(-not ($entries.path -contains 'Lantern.exe')){throw (Get-LanternText 1483)}
    foreach($entry in $entries) {
        $source=Below $payloadRoot $entry.path;Assert-NoLink $source $payloadRoot
        if(-not (Test-Path -LiteralPath $source -PathType Leaf) -or (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ne $entry.sha256){throw ((Get-LanternText 1484)+$entry.path)}
    }
    if(-not $InstallDirectory) {
        $running=@(Get-Process -Name Lantern -ErrorAction SilentlyContinue | Where-Object {$_.Path -and [IO.Path]::GetFileName($_.Path) -eq 'Lantern.exe'} | Select-Object -ExpandProperty Path -Unique)
        if($running.Count -eq 1){$InstallDirectory=Split-Path -Parent $running[0]}
        else {
            $targets=@();$shell=New-Object -ComObject WScript.Shell
            foreach($menu in @([Environment]::GetFolderPath('StartMenu'),[Environment]::GetFolderPath('CommonStartMenu'))) {
                foreach($link in Get-ChildItem -LiteralPath $menu -Filter '*.lnk' -Recurse -File -ErrorAction SilentlyContinue) {
                    if($link.BaseName -match 'Lantern|闪传') {
                        $shortcut=$shell.CreateShortcut($link.FullName);$target=$shortcut.TargetPath
                        if($target -and [IO.Path]::GetFileName($target) -eq 'Lantern.exe' -and (Test-Path -LiteralPath $target)){$targets+=Split-Path -Parent $target}
                    }
                }
            }
            $targets=@($targets | Select-Object -Unique)
            if($targets.Count -eq 1){$InstallDirectory=$targets[0]}
        }
    }
    if(-not $InstallDirectory) {
        if($NonInteractive){throw (Get-LanternText 1486)}
        $dialog=New-Object System.Windows.Forms.FolderBrowserDialog
        $dialog.Description=(Get-LanternText 1487)
        if($dialog.ShowDialog() -ne 'OK'){return};$InstallDirectory=$dialog.SelectedPath;$dialog.Dispose()
    }
    $targetRoot=[IO.Path]::GetFullPath($InstallDirectory).TrimEnd('\')
    if(-not (Test-Path -LiteralPath (Join-Path $targetRoot 'Lantern.exe') -PathType Leaf)){throw (Get-LanternText 1488)}
    Assert-NoLink $targetRoot $targetRoot
    if($targetRoot -eq $payloadRoot){throw (Get-LanternText 1489)}
    foreach($entry in $entries){Assert-NoLink (Below $targetRoot $entry.path) $targetRoot}
    if($VerifiedPackage){
        $localVersionText=([Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $targetRoot 'Lantern.dll')).ProductVersion -split '\+')[0]
        if([version]$manifest.version -le [version]$localVersionText){throw (Get-LanternText 1490)}
        if(-not $NonInteractive){
            $choice=[System.Windows.Forms.MessageBox]::Show((Get-LanternText 1491 -version $manifest.version),(Get-LanternText 1492),'OKCancel','Information')
            if($choice -ne 'OK'){return}
        }
    }
    while(@(Get-Process -Name Lantern -ErrorAction SilentlyContinue | Where-Object {$_.Path -and [IO.Path]::GetFullPath($_.Path) -eq (Join-Path $targetRoot 'Lantern.exe')}).Count -gt 0) {
        if($ForceClose) {
            foreach($process in Get-Process -Name Lantern -ErrorAction SilentlyContinue | Where-Object {$_.Path -and [IO.Path]::GetFullPath($_.Path) -eq (Join-Path $targetRoot 'Lantern.exe')}) {
                $null=$process.CloseMainWindow()
                if(-not $process.WaitForExit(3000)) {
                    $still=Get-Process -Id $process.Id -ErrorAction SilentlyContinue
                    if($still -and $still.Path -eq (Join-Path $targetRoot 'Lantern.exe')){Stop-Process -Id $still.Id -Force}
                }
            }
            continue
        }
        if($NonInteractive){throw (Get-LanternText 1493)}
        $choice=[System.Windows.Forms.MessageBox]::Show((Get-LanternText 1494 -folder $targetRoot),(Get-LanternText 1495),'RetryCancel','Information')
        if($choice -ne 'Retry'){return}
    }
    $oldFiles=@()
    $oldManifest=Join-Path $targetRoot 'release-files.json'
    if(Test-Path -LiteralPath $oldManifest){try{$oldFiles=@((Get-Content -LiteralPath $oldManifest -Encoding UTF8 -Raw|ConvertFrom-Json).files.path)}catch{}}
    foreach($entry in $entries) {
        $source=Below $payloadRoot $entry.path;$target=Below $targetRoot $entry.path
        $null=New-Item -ItemType Directory -Path ([IO.Path]::GetDirectoryName($target)) -Force
        $temporary=$target+'.lantern-update.tmp';Copy-Item -LiteralPath $source -Destination $temporary -Force
        if((Get-FileHash -LiteralPath $temporary).Hash -ne $entry.sha256){throw ((Get-LanternText 1496)+$entry.path)}
        Move-Item -LiteralPath $temporary -Destination $target -Force
    }
    # Remove only files owned by the previous package. User data remains in its original directory.
    foreach($relative in $oldFiles) {
        if($entries.path -notcontains $relative) {
            $obsolete=Below $targetRoot $relative;Assert-NoLink $obsolete $targetRoot
            if(Test-Path -LiteralPath $obsolete -PathType Leaf){Remove-Item -LiteralPath $obsolete -Force}
        }
    }
    Copy-Item -LiteralPath (Join-Path $payloadRoot 'release-files.json') -Destination $oldManifest -Force
    Write-Output (Get-LanternText 1497 -version $manifest.version -folder $targetRoot)
    if(-not $NoLaunch){Start-Process -FilePath (Join-Path $targetRoot 'Lantern.exe') -WorkingDirectory $targetRoot -WindowStyle Hidden}
} catch {
    if(-not $NonInteractive){$null=[System.Windows.Forms.MessageBox]::Show($_.Exception.Message,(Get-LanternText 1270),'OK','Error')}
    throw
} finally {
    if($stagingRoot -and (Test-Path -LiteralPath $stagingRoot)) {
        Assert-NoLink $stagingRoot $stagingRoot
        Remove-Item -LiteralPath $stagingRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
