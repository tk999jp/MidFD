function Get-PackageRelativePath([string]$packageRoot, [string]$fullPath) {
    return [System.IO.Path]::GetRelativePath($packageRoot, $fullPath).Replace([System.IO.Path]::DirectorySeparatorChar, '/')
}

function Copy-FddThirdPartyLicenseMaterials([string]$repoRoot, [string]$packageRoot) {
    $sourceRoot = Join-Path $repoRoot 'packaging/licenses/third-party'
    $noticeSource = Join-Path $repoRoot 'packaging/licenses/THIRD-PARTY-NOTICES.txt'
    if (-not (Test-Path -LiteralPath $sourceRoot -PathType Container) -or
        -not (Test-Path -LiteralPath $noticeSource -PathType Leaf)) {
        throw 'FDD third-party license source materials are missing from packaging/licenses.'
    }
    if (-not (Test-Path -LiteralPath $packageRoot -PathType Container)) {
        $null = New-Item -ItemType Directory -Path $packageRoot -Force
    }

    Copy-Item -LiteralPath $noticeSource -Destination (Join-Path $packageRoot 'THIRD-PARTY-NOTICES.txt') -Force
    $destinationRoot = Join-Path $packageRoot 'licenses/third-party'
    $null = New-Item -ItemType Directory -Path $destinationRoot -Force
    Get-ChildItem -LiteralPath $sourceRoot -Force | Copy-Item -Destination $destinationRoot -Recurse -Force
}

function Test-ForbiddenPackagePath([string]$relativePath) {
    $forbiddenSegments = @('.codex', '.git', '.vs', '.vscode', 'artifacts', 'Poc', 'scratch', 'scripts', 'src', 'tests')
    $segments = $relativePath -split '[\\/]'
    foreach ($segment in $segments) {
        if ($forbiddenSegments -contains $segment) { return $true }
    }
    return $false
}

function Test-ForbiddenPackageFile([string]$relativePath) {
    $forbiddenExtensions = @('.pdb', '.cs', '.c', '.h', '.def', '.csproj', '.sln', '.props', '.targets', '.ps1')
    if ($forbiddenExtensions -contains [System.IO.Path]::GetExtension($relativePath)) { return $true }
    $forbiddenRuntimeFiles = @('coreclr.dll', 'hostfxr.dll', 'System.Private.CoreLib.dll')
    return $forbiddenRuntimeFiles -contains [System.IO.Path]::GetFileName($relativePath)
}

function Get-PackagePeMachine([string]$filePath) {
    $stream = [System.IO.File]::OpenRead($filePath)
    $reader = [System.IO.BinaryReader]::new($stream)
    try {
        if ($stream.Length -lt 64) { throw 'file is shorter than a DOS header' }
        $stream.Position = 0x3c
        $peOffset = $reader.ReadInt32()
        if ($peOffset -lt 0 -or ([long]$peOffset + 6) -gt $stream.Length) {
            throw 'PE header offset is outside the file'
        }
        $stream.Position = $peOffset
        if ($reader.ReadUInt32() -ne 0x00004550) { throw 'PE signature is invalid' }
        return [int]$reader.ReadUInt16()
    }
    finally {
        $reader.Dispose()
    }
}

function Assert-FddThirdPartyLicenseClosure([string]$packageRoot) {
    $noticePath = Join-Path $packageRoot 'THIRD-PARTY-NOTICES.txt'
    $manifestPath = Join-Path $packageRoot 'licenses/third-party/manifest.json'
    $depsPath = Join-Path $packageRoot 'MidFD.deps.json'
    foreach ($path in @($noticePath, $manifestPath, $depsPath)) {
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
            throw "Package gate failed: FDD third-party license closure is missing $([System.IO.Path]::GetRelativePath($packageRoot, $path).Replace('\', '/'))"
        }
    }

    try {
        $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
        $dependencies = Get-Content -LiteralPath $depsPath -Raw | ConvertFrom-Json
    }
    catch {
        throw "Package gate failed: FDD third-party license manifest or MidFD.deps.json is invalid: $($_.Exception.Message)"
    }

    if ($manifest.schemaVersion -ne 1 -or $manifest.deployment -ne 'framework-dependent' -or $manifest.selfContainedRuntimePacksIncluded -ne $false) {
        throw 'Package gate failed: FDD third-party license manifest has invalid deployment metadata'
    }

    $actualPackageSet = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($library in $dependencies.libraries.PSObject.Properties) {
        if ($library.Value.type -eq 'package') { [void]$actualPackageSet.Add($library.Name) }
    }
    $manifestPackageSet = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($package in @($manifest.packages)) {
        if ([string]::IsNullOrWhiteSpace($package.id) -or [string]::IsNullOrWhiteSpace($package.version)) { continue }
        [void]$manifestPackageSet.Add("$($package.id)/$($package.version)")
    }
    $missingManifestEntries = @($actualPackageSet | Where-Object { -not $manifestPackageSet.Contains($_) } | Sort-Object)
    $extraManifestEntries = @($manifestPackageSet | Where-Object { -not $actualPackageSet.Contains($_) } | Sort-Object)
    if ($missingManifestEntries.Count -gt 0 -or $extraManifestEntries.Count -gt 0 -or $actualPackageSet.Count -ne $manifestPackageSet.Count) {
        $details = @()
        if ($missingManifestEntries.Count -gt 0) { $details += "missing from license manifest: $($missingManifestEntries -join ', ')" }
        if ($extraManifestEntries.Count -gt 0) { $details += "not present in FDD dependencies: $($extraManifestEntries -join ', ')" }
        throw "Package gate failed: FDD package/license closure mismatch: $($details -join '; ')"
    }

    $packageRootFull = [System.IO.Path]::GetFullPath((Resolve-Path -LiteralPath $packageRoot).Path).TrimEnd([System.IO.Path]::DirectorySeparatorChar) + [System.IO.Path]::DirectorySeparatorChar
    $noticeText = Get-Content -LiteralPath $noticePath -Raw
    foreach ($package in @($manifest.packages)) {
        $key = "$($package.id)/$($package.version)"
        if (-not $actualPackageSet.Contains($key) -or [string]::IsNullOrWhiteSpace($package.license) -or
            [string]::IsNullOrWhiteSpace($package.licenseFile)) {
            throw "Package gate failed: FDD license manifest contains an invalid package record: $key"
        }

        $paths = @($package.licenseFile) + @($package.additionalFiles) + @($package.sourceProvisionFile)
        foreach ($relativePath in $paths) {
            if ([string]::IsNullOrWhiteSpace($relativePath)) { continue }
            if ([System.IO.Path]::IsPathRooted($relativePath) -or $relativePath -match '(^|[/\\])\.\.([/\\]|$)') {
                throw "Package gate failed: FDD license manifest path is unsafe for ${key}: $relativePath"
            }
            $normalizedPath = $relativePath.Replace('/', [System.IO.Path]::DirectorySeparatorChar)
            $fullPath = [System.IO.Path]::GetFullPath((Join-Path $packageRoot $normalizedPath))
            if (-not $fullPath.StartsWith($packageRootFull, [System.StringComparison]::OrdinalIgnoreCase) -or
                -not (Test-Path -LiteralPath $fullPath -PathType Leaf)) {
                throw "Package gate failed: FDD license file is missing or outside the package for ${key}: $relativePath"
            }
            if ((Get-Item -LiteralPath $fullPath).Length -le 0) {
                throw "Package gate failed: FDD license or source file is empty for ${key}: $relativePath"
            }
        }

        $noticeEntryPattern = '(?i)(?:^|[\s,])' + [regex]::Escape($package.id) + '\s+' + [regex]::Escape($package.version) + '\b'
        if (-not [regex]::IsMatch($noticeText, $noticeEntryPattern)) {
            throw "Package gate failed: THIRD-PARTY-NOTICES.txt has no package/version entry for $key"
        }
    }

    $sqliteEvidence = $manifest.sourceGearNativeEvidence
    $sqlitePackage = @($manifest.packages | Where-Object { $_.id -eq 'SourceGear.sqlite3' }) | Select-Object -First 1
    if ($null -eq $sqlitePackage -or $sqliteEvidence.packageId -ne 'SourceGear.sqlite3' -or
        $sqliteEvidence.packageVersion -ne $sqlitePackage.version -or [string]::IsNullOrWhiteSpace($sqliteEvidence.sqliteSourceId)) {
        throw 'Package gate failed: FDD SourceGear.sqlite3 version-specific SQLite evidence is missing'
    }
    $sqliteVersionParts = $sqlitePackage.version.Split('.')
    $expectedSqliteVersion = $sqliteVersionParts[0..2] -join '.'
    if ($sqliteEvidence.sqliteVersion -ne $expectedSqliteVersion) {
        throw 'Package gate failed: FDD SourceGear.sqlite3 evidence does not match the package SQLite version'
    }
    $sqliteBinaryPath = Join-Path $packageRoot $sqliteEvidence.nativeFile
    if (-not (Test-Path -LiteralPath $sqliteBinaryPath -PathType Leaf)) {
        throw "Package gate failed: FDD SourceGear.sqlite3 native binary is missing: $($sqliteEvidence.nativeFile)"
    }
    if (-not [string]::IsNullOrWhiteSpace($sqliteEvidence.nativeFileSha256)) {
        $actualSqliteHash = (Get-FileHash -LiteralPath $sqliteBinaryPath -Algorithm SHA256).Hash
        if (-not [string]::Equals($actualSqliteHash, $sqliteEvidence.nativeFileSha256, [System.StringComparison]::OrdinalIgnoreCase)) {
            throw 'Package gate failed: FDD SourceGear.sqlite3 native binary does not match its recorded version-specific evidence'
        }
    }

    $exCssPackage = @($manifest.packages | Where-Object { $_.id -eq 'ExCSS' -and $_.version -eq '4.2.3' }) | Select-Object -First 1
    if ($null -eq $exCssPackage -or $exCssPackage.license -ne 'MIT' -or
        $exCssPackage.authors -ne 'Tyler Brinks' -or
        $exCssPackage.licenseSourceUrl -ne 'https://raw.githubusercontent.com/TylerBrinks/ExCSS/v4.2.3/license.txt' -or
        $exCssPackage.licenseSourceBlobSha -ne 'd216c3c38cc7bcac805efa42cfdbffa88c54c22f' -or
        $exCssPackage.copyrightNoticeStatus -notmatch '\[year\].*\[fullname\]') {
        throw 'Package gate failed: FDD ExCSS 4.2.3 license provenance or unmodified copyright placeholder is missing'
    }
    $exCssLicensePath = Join-Path $packageRoot $exCssPackage.licenseFile
    $exCssLicenseText = Get-Content -LiteralPath $exCssLicensePath -Raw
    if ($exCssLicenseText -notmatch '(?m)^Copyright \(c\) \[year\] \[fullname\]$' -or
        [string]::IsNullOrWhiteSpace($exCssPackage.licenseSha256) -or
        -not [string]::Equals((Get-FileHash -LiteralPath $exCssLicensePath -Algorithm SHA256).Hash, $exCssPackage.licenseSha256, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw 'Package gate failed: FDD ExCSS 4.2.3 source license copyright placeholder was altered'
    }

    $tagLibPackage = @($manifest.packages | Where-Object { $_.id -eq 'TagLibSharp' }) | Select-Object -First 1
    if ($null -eq $tagLibPackage -or $tagLibPackage.license -ne 'LGPL-2.1-only' -or
        [string]::IsNullOrWhiteSpace($tagLibPackage.sourceArchiveUrl) -or
        $tagLibPackage.sourceArchiveUrl -notmatch 'TaglibSharp-2\.3\.0\.0' -or
        [string]::IsNullOrWhiteSpace($tagLibPackage.sourceProvisionFile) -or
        [string]::IsNullOrWhiteSpace($tagLibPackage.sourceArchiveFile) -or
        [string]::IsNullOrWhiteSpace($tagLibPackage.sourceArchiveCommit) -or
        [string]::IsNullOrWhiteSpace($tagLibPackage.sourceArchiveSha256) -or
        [long]$tagLibPackage.sourceArchiveSizeBytes -le 0 -or
        @($tagLibPackage.additionalFiles) -notcontains $tagLibPackage.sourceArchiveFile -or
        [string]::IsNullOrWhiteSpace($tagLibPackage.assemblyIdentity)) {
        throw 'Package gate failed: FDD TagLibSharp LGPL source provision is missing or not version-specific'
    }
    $tagLibSourcePath = Join-Path $packageRoot $tagLibPackage.sourceProvisionFile
    $tagLibArchivePath = Join-Path $packageRoot $tagLibPackage.sourceArchiveFile
    $tagLibSourceText = Get-Content -LiteralPath $tagLibSourcePath -Raw
    if (-not $tagLibSourceText.Contains($tagLibPackage.sourceArchiveUrl) -or
        -not $tagLibSourceText.Contains($tagLibPackage.assemblyIdentity) -or
        -not $tagLibSourceText.Contains($tagLibPackage.sourceArchiveCommit) -or
        -not $tagLibSourceText.Contains($tagLibPackage.sourceArchiveSha256) -or
        -not $tagLibSourceText.Contains([string]$tagLibPackage.sourceArchiveSizeBytes) -or
        $tagLibSourceText -notmatch '(?i)COPYING') {
        throw 'Package gate failed: FDD TagLibSharp source instructions do not match its archive provenance'
    }
    $tagLibArchive = Get-Item -LiteralPath $tagLibArchivePath
    if ($tagLibArchive.Length -ne [long]$tagLibPackage.sourceArchiveSizeBytes) {
        throw 'Package gate failed: FDD TagLibSharp source archive size does not match the manifest'
    }
    $tagLibArchiveHash = (Get-FileHash -LiteralPath $tagLibArchivePath -Algorithm SHA256).Hash
    if (-not [string]::Equals($tagLibArchiveHash, $tagLibPackage.sourceArchiveSha256, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw 'Package gate failed: FDD TagLibSharp source archive SHA-256 does not match the manifest'
    }
    $tagLibRuntimeAssetFound = $false
    foreach ($target in $dependencies.targets.PSObject.Properties) {
        $tagLibTarget = $target.Value.PSObject.Properties["TagLibSharp/$($tagLibPackage.version)"]
        if ($null -eq $tagLibTarget -or $null -eq $tagLibTarget.Value.runtime) { continue }
        if (@($tagLibTarget.Value.runtime.PSObject.Properties.Name | Where-Object { [System.IO.Path]::GetFileName($_) -ieq 'TagLibSharp.dll' }).Count -gt 0) {
            $tagLibRuntimeAssetFound = $true
        }
    }
    if (-not $tagLibRuntimeAssetFound) {
        throw 'Package gate failed: FDD TagLibSharp must remain a separate runtime DLL asset'
    }
}

function Assert-PackageContents([string]$packageRoot, [bool]$IncludeFull = $false) {
    if (-not (Test-Path $packageRoot -PathType Container)) {
        throw "Package gate failed: package root is missing: $packageRoot"
    }

    $requiredFiles = @(
        'MidFD.exe',
        'MidFD.dll',
        'MidFD.deps.json',
        'MidFD.runtimeconfig.json',
        'MidPlayer.Lite.dll',
        'MidPlayer.Playback.dll',
        'NAudio.dll',
        'NAudio.Core.dll',
        'NAudio.Midi.dll',
        'NAudio.Sampler.dll',
        'NAudio.SoundFile.dll',
        'NAudio.Wasapi.dll',
        'NAudio.WinMM.dll',
        'TagLibSharp.dll',
        'MidFD.FileOperationHelper.exe',
        'MidFD.FileOperationHelper.dll',
        'MidFD.FileOperationHelper.deps.json',
        'MidFD.FileOperationHelper.runtimeconfig.json',
        'SusieHost32\SusieHost32.exe',
        'SusieHost32\SusieHost32.dll',
        'SusieHost32\SusieHost32.deps.json',
        'SusieHost32\SusieHost32.runtimeconfig.json',
        'SusieHost64\SusieHost64.exe',
        'SusieHost64\SusieHost64.dll',
        'SusieHost64\SusieHost64.deps.json',
        'SusieHost64\SusieHost64.runtimeconfig.json',
        'README_FIRST.txt',
        'README.md',
        'documents.md',
        'documents_en.md',
        'CHANGELOG.md',
        'CHANGELOG_en.md',
        'LICENSE'
    )
    $requiredDirectories = @('UserDocs')
    if ($IncludeFull) {
        $requiredFiles += @('MidPlayer.Full.dll')
    }
    $requiredUserDocs = @('INSTALL.md', 'BUILD.md', 'KEYBINDINGS.md', 'PROFILES.md', 'SUPPORT.md', 'USER_GUIDE.md',
        'en/INSTALL.md', 'en/BUILD.md', 'en/KEYBINDINGS.md', 'en/PROFILES.md', 'en/SUPPORT.md', 'en/USER_GUIDE.md')
    $missing = [System.Collections.Generic.List[string]]::new()

    foreach ($relativePath in $requiredFiles) {
        if (-not (Test-Path (Join-Path $packageRoot $relativePath) -PathType Leaf)) {
            $missing.Add($relativePath)
        }
    }
    foreach ($relativePath in $requiredDirectories) {
        if (-not (Test-Path (Join-Path $packageRoot $relativePath) -PathType Container)) {
            $missing.Add($relativePath + '/')
        }
    }
    foreach ($relativePath in $requiredUserDocs) {
        $userDocPath = Join-Path $packageRoot (Join-Path 'UserDocs' $relativePath)
        if (-not (Test-Path $userDocPath -PathType Leaf)) {
            $missing.Add((Join-Path 'UserDocs' $relativePath).Replace([System.IO.Path]::DirectorySeparatorChar, '/'))
        }
    }

    $dependencyFiles = @(Get-ChildItem $packageRoot -Recurse -Force -Filter '*.deps.json' -File)
    $dependencyText = ($dependencyFiles | ForEach-Object { Get-Content -LiteralPath $_.FullName -Raw }) -join "`n"
    $libVlcFiles = @(Get-ChildItem $packageRoot -Recurse -Force -File | Where-Object {
        $_.Name -match '^(LibVLCSharp(\.|$)|VideoLAN\.LibVLC(\.|$)|libvlc(\.|$)|SkiaSharp(\.|$)|libSkiaSharp(\.|$))'
    })
    $libVlcDirectories = @(Get-ChildItem $packageRoot -Recurse -Force -Directory | Where-Object {
        $_.Name -ieq 'libvlc'
    })
    if ($libVlcFiles.Count -gt 0 -or $libVlcDirectories.Count -gt 0 -or $dependencyText -match '(?i)LibVLCSharp|VideoLAN\.LibVLC|SkiaSharp') {
        $missing.Add('package must not contain LibVLC or SkiaSharp artifacts/references')
    }
    if ($dependencyText -notmatch '(?i)MidPlayer\.Playback/' -or
        $dependencyText -notmatch '(?i)NAudio/|NAudio\.Core/' -or
        $dependencyText -notmatch '(?i)TagLibSharp/') {
        $missing.Add('MidFD package must include shared audio playback and its runtime dependencies')
    }

    $standaloneFiles = @(Get-ChildItem $packageRoot -Recurse -Force -File | Where-Object {
        $_.Name -match '^MidPlayer\.(exe|dll|deps\.json|runtimeconfig\.json)$'
    })
    if ($standaloneFiles.Count -gt 0) {
        $missing.Add('MidFD package must not contain standalone MidPlayer artifacts')
    }
    $fullExtensionFiles = @(Get-ChildItem $packageRoot -Recurse -Force -File | Where-Object { $_.Name -match '^MidPlayer\.Full(\.|$)' })
    if (-not $IncludeFull -and $fullExtensionFiles.Count -gt 0) {
        $missing.Add('Standard package must not contain MidPlayer.Full.dll')
    }

    $expectedMachines = [ordered]@{
        'MidFD.exe' = 0x8664
        'MidFD.FileOperationHelper.exe' = 0x8664
        'SusieHost32/SusieHost32.exe' = 0x014c
        'SusieHost64/SusieHost64.exe' = 0x8664
    }
    $architectureFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($relativePath in $expectedMachines.Keys) {
        $normalizedPath = $relativePath.Replace('/', [System.IO.Path]::DirectorySeparatorChar)
        $executablePath = Join-Path $packageRoot $normalizedPath
        if (-not (Test-Path $executablePath -PathType Leaf)) { continue }
        try {
            $actualMachine = Get-PackagePeMachine $executablePath
            if ($actualMachine -ne $expectedMachines[$relativePath]) {
                $architectureFailures.Add("$relativePath has PE machine 0x$('{0:X4}' -f $actualMachine); expected 0x$('{0:X4}' -f $expectedMachines[$relativePath])")
            }
        }
        catch {
            $architectureFailures.Add("$relativePath is not a valid PE executable")
        }
    }

    $forbidden = Get-ChildItem $packageRoot -Recurse -Force -File | ForEach-Object {
        $relativePath = Get-PackageRelativePath $packageRoot $_.FullName
        if (Test-ForbiddenPackageFile $relativePath -or (Test-ForbiddenPackagePath $relativePath)) { $relativePath }
    }
    $forbiddenDirectories = Get-ChildItem $packageRoot -Recurse -Force -Directory | ForEach-Object {
        $relativePath = Get-PackageRelativePath $packageRoot $_.FullName
        if (Test-ForbiddenPackagePath $relativePath) { $relativePath }
    }
    if ($missing.Count -gt 0 -or $architectureFailures.Count -gt 0 -or @($forbidden).Count -gt 0 -or @($forbiddenDirectories).Count -gt 0) {
        $details = @()
        if ($missing.Count -gt 0) { $details += "missing: $($missing -join ', ')" }
        if ($architectureFailures.Count -gt 0) { $details += "invalid executable architecture: $($architectureFailures -join ', ')" }
        if (@($forbidden).Count -gt 0) { $details += "forbidden: $($forbidden -join ', ')" }
        if (@($forbiddenDirectories).Count -gt 0) { $details += "forbidden directories: $($forbiddenDirectories -join ', ')" }
        throw "Package gate failed: $($details -join '; ')"
    }
    Assert-FddThirdPartyLicenseClosure $packageRoot
}

function Assert-StandalonePackageContents([string]$packageRoot) {
    if (-not (Test-Path $packageRoot -PathType Container)) {
        throw "Standalone package gate failed: package root is missing: $packageRoot"
    }

    $requiredFiles = @(
        'MidPlayer.exe',
        'MidPlayer.dll',
        'MidPlayer.deps.json',
        'MidPlayer.runtimeconfig.json',
        'MidPlayer.Lite.dll',
        'MidPlayer.Playback.dll',
        'MidPlayer.Full.dll',
        'SusieHost32\SusieHost32.exe',
        'SusieHost32\SusieHost32.dll',
        'SusieHost32\SusieHost32.deps.json',
        'SusieHost32\SusieHost32.runtimeconfig.json',
        'SusieHost64\SusieHost64.exe',
        'SusieHost64\SusieHost64.dll',
        'SusieHost64\SusieHost64.deps.json',
        'SusieHost64\SusieHost64.runtimeconfig.json',
        'README_FIRST.txt', 'README.md', 'CHANGELOG.md', 'LICENSE'
    )
    $missing = [System.Collections.Generic.List[string]]::new()
    foreach ($relativePath in $requiredFiles) {
        if (-not (Test-Path (Join-Path $packageRoot $relativePath) -PathType Leaf)) { $missing.Add($relativePath) }
    }
    foreach ($relativePath in @('MidFD.exe', 'MidFD.dll', 'MidFD.deps.json', 'MidFD.runtimeconfig.json',
                                'MidFD.FileOperationHelper.exe', 'MidFD.FileOperationHelper.dll')) {
        if (Test-Path (Join-Path $packageRoot $relativePath)) { $missing.Add("Standalone package must not contain $relativePath") }
    }

    $dependencyFiles = @(Get-ChildItem $packageRoot -Recurse -Force -Filter '*.deps.json' -File)
    $dependencyText = ($dependencyFiles | ForEach-Object { Get-Content -LiteralPath $_.FullName -Raw }) -join "`n"
    $libVlcFiles = @(Get-ChildItem $packageRoot -Recurse -Force -File | Where-Object {
        $_.Name -match '^(LibVLCSharp(\.|$)|VideoLAN\.LibVLC(\.|$)|libvlc(\.|$)|SkiaSharp(\.|$)|libSkiaSharp(\.|$))'
    })
    $libVlcDirectories = @(Get-ChildItem $packageRoot -Recurse -Force -Directory | Where-Object { $_.Name -ieq 'libvlc' })
    if ($libVlcFiles.Count -gt 0 -or $libVlcDirectories.Count -gt 0 -or $dependencyText -match '(?i)LibVLCSharp|VideoLAN\.LibVLC|SkiaSharp') {
        $missing.Add('Standalone package must not contain LibVLC or SkiaSharp artifacts/references')
    }
    if ($dependencyText -notmatch '(?i)MidPlayer\.Playback/' -or
        $dependencyText -notmatch '(?i)NAudio/|NAudio\.Core/' -or
        $dependencyText -notmatch '(?i)TagLibSharp/') {
        $missing.Add('Standalone package must include shared audio playback and its runtime dependencies')
    }

    $soundAssets = @(Get-ChildItem $packageRoot -Recurse -Force -File | Where-Object { $_.Extension -in @('.sf2', '.sfz') })
    if ($soundAssets.Count -gt 0) { $missing.Add('Standalone package must not bundle SoundFont or SFZ instruments') }

    $expectedMachines = @{
        'MidPlayer.exe' = 0x8664
        'SusieHost32/SusieHost32.exe' = 0x014c
        'SusieHost64/SusieHost64.exe' = 0x8664
    }
    $architectureFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($relativePath in $expectedMachines.Keys) {
        $executablePath = Join-Path $packageRoot $relativePath.Replace('/', [System.IO.Path]::DirectorySeparatorChar)
        if (-not (Test-Path $executablePath -PathType Leaf)) { continue }
        try {
            $actualMachine = Get-PackagePeMachine $executablePath
            if ($actualMachine -ne $expectedMachines[$relativePath]) {
                $architectureFailures.Add("$relativePath has PE machine 0x$('{0:X4}' -f $actualMachine); expected 0x$('{0:X4}' -f $expectedMachines[$relativePath])")
            }
        }
        catch { $architectureFailures.Add("$relativePath is not a valid PE executable") }
    }

    $forbidden = Get-ChildItem $packageRoot -Recurse -Force -File | ForEach-Object {
        $relativePath = Get-PackageRelativePath $packageRoot $_.FullName
        if (Test-ForbiddenPackageFile $relativePath -or (Test-ForbiddenPackagePath $relativePath)) { $relativePath }
    }
    $forbiddenDirectories = Get-ChildItem $packageRoot -Recurse -Force -Directory | ForEach-Object {
        $relativePath = Get-PackageRelativePath $packageRoot $_.FullName
        if (Test-ForbiddenPackagePath $relativePath) { $relativePath }
    }
    if ($missing.Count -gt 0 -or $architectureFailures.Count -gt 0 -or @($forbidden).Count -gt 0 -or @($forbiddenDirectories).Count -gt 0) {
        $details = @()
        if ($missing.Count -gt 0) { $details += "missing/forbidden: $($missing -join ', ')" }
        if ($architectureFailures.Count -gt 0) { $details += "invalid executable architecture: $($architectureFailures -join ', ')" }
        if (@($forbidden).Count -gt 0) { $details += "forbidden: $($forbidden -join ', ')" }
        if (@($forbiddenDirectories).Count -gt 0) { $details += "forbidden directories: $($forbiddenDirectories -join ', ')" }
        throw "Standalone package gate failed: $($details -join '; ')"
    }
}
