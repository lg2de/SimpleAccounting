<#
  Updates an installation of SimpleAccounting.
  The script is started by the application (see ApplicationUpdate.cs).
  It is tested by tests/Scripts/UpdateApplication.Tests.ps1.

  It can also be used stand-alone to update an existing installation, e.g. by a one-liner from the web page.
  Without target folder, the installation is detected by the running application or in the current folder.
  Without asset URL, the latest release package matching the installation is downloaded.
  Without expected version, the package is installed only if it is newer than the installation
  (or if the version of the installation is unknown).

  Steps:
  1. wait for the application to exit (detected applications are asked to close)
  2. download the package (or package the current installation for a dry run)
  3. extract the package into a staging folder and verify the contained version
     (without expected version: skip steps 4 to 6 if the installation is up to date)
  4. copy the files into the installation folder (in a separate elevated process if required)
  5. verify the installed version
  6. write the result into the status file which is evaluated by the application on next start
  7. restart the application

  Everything is logged into the log file.
#>
param (
  # the installation folder, detected if not specified
  [string]$targetFolder,
  # the package to be installed, latest release if not specified
  [string]$assetUrl,
  # the application process to wait for, detected with the installation folder if not specified
  [int]$processId,
  # the version contained in the package, the package must be newer than the installation if not specified
  # (or the version of the installation is unknown)
  [string]$expectedVersion,
  # the file to write the result into, evaluated by the application on next start
  [string]$statusFile = (Join-Path $env:TEMP "SimpleAccounting-UpdateStatus.json"),
  # the file to log all steps into
  [string]$logFile = (Join-Path $env:TEMP "SimpleAccounting-Update.log"),
  # 1 to re-install the current installation instead of downloading a package
  [int]$dryRun,
  # for testing: do not restart the application
  [switch]$noRestart,
  # for testing: use the separate installation process even if not required
  [switch]$forceInstallProcess,
  # internal: the script is invoked as separate installation process
  [switch]$installOnly,
  # internal: the folder containing the files to be installed (with -installOnly)
  [string]$stagingFolder
)

$ErrorActionPreference = "Stop"
# progress bar slows down downloads significantly
$ProgressPreference = "SilentlyContinue"
# All messages are shown in the console as information, see Write-Log.
$InformationPreference = "Continue"
$applicationFileName = "SimpleAccounting.exe"
$scriptArguments = ($PSBoundParameters.GetEnumerator() | ForEach-Object { "-$($_.Key) '$($_.Value)'" }) -join " "
$logEnabled = $false

function Start-Logging {
  try {
    $header = "SimpleAccounting update started by $env:USERNAME on $env:COMPUTERNAME" +
      " with PowerShell $($PSVersionTable.PSVersion) and arguments: $scriptArguments"
    Set-Content -LiteralPath $logFile -Value $header -Encoding UTF8
    $script:logEnabled = $true
  } catch {
    Write-Information "Logging into '$logFile' is not possible: $($_.Exception.Message)"
  }
}

function Write-Log([string]$message, [switch]$logFileOnly) {
  # details (e.g. output of tools) are written into the log file only to keep the console readable
  if (-not $logFileOnly) {
    Write-Information $message
  }
  if ($script:logEnabled) {
    # logging must never break the update
    $line = "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $message"
    Add-Content -LiteralPath $logFile -Value $line -Encoding UTF8 -ErrorAction SilentlyContinue
  }
}

function Show-Application($process) {
  $handle = $process.MainWindowHandle
  if ($null -eq $handle -or $handle -eq [IntPtr]::Zero) {
    return
  }

  if (-not ("SimpleAccountingUpdate.User32" -as [type])) {
    Add-Type -Namespace SimpleAccountingUpdate -Name User32 -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
[DllImport("user32.dll")] public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
'@
  }

  if ([SimpleAccountingUpdate.User32]::IsIconic($handle)) {
    $swRestore = 9
    $null = [SimpleAccountingUpdate.User32]::ShowWindow($handle, $swRestore)
  }

  # Windows allows changing the foreground window only by the process which received the last input.
  # The user typed into the console, so pressing the ALT key is simulated to get the permission.
  $vkMenu = 0x12
  $keyUp = 2
  [SimpleAccountingUpdate.User32]::keybd_event($vkMenu, 0, 0, [UIntPtr]::Zero)
  [SimpleAccountingUpdate.User32]::keybd_event($vkMenu, 0, $keyUp, [UIntPtr]::Zero)
  $null = [SimpleAccountingUpdate.User32]::SetForegroundWindow($handle)
}

function Find-Installation {
  $processes = @(Get-Process -Name "SimpleAccounting" -ErrorAction SilentlyContinue | Where-Object { $_.Path })
  $folders = @($processes | ForEach-Object { Split-Path -Parent $_.Path } | Sort-Object -Unique)
  if ($folders.Count -gt 1) {
    throw "Several installations of SimpleAccounting are running: $($folders -join ', '). " +
      "Please close all applications except the one to be updated."
  }

  if ($folders.Count -eq 1) {
    $processIds = @($processes | ForEach-Object { $_.Id })
    Write-Log "Found running application (process $($processIds -join ', ')) in '$($folders[0])', asking it to close..."
    # The application asks the user to save modified data, so it must be visible in front of the console.
    $processes | ForEach-Object {
      Show-Application $_
      $null = $_.CloseMainWindow()
    }
    return [PSCustomObject]@{ Folder = $folders[0]; ProcessIds = $processIds }
  }

  $currentFolder = (Get-Location).ProviderPath
  if (Test-Path -LiteralPath (Join-Path $currentFolder $applicationFileName)) {
    Write-Log "Found application in current folder '$currentFolder'."
    return [PSCustomObject]@{ Folder = $currentFolder; ProcessIds = @() }
  }

  throw "No installation of SimpleAccounting found. " +
    "Please start SimpleAccounting or run the script in the installation folder."
}

function Get-LatestPackageUrl([string]$folder) {
  # The self-contained package contains the .NET runtime.
  $packageName = "SimpleAccounting.zip"
  if (Test-Path -LiteralPath (Join-Path $folder "coreclr.dll")) {
    $packageName = "SimpleAccounting-self-contained.zip"
  }

  return "https://github.com/lg2de/SimpleAccounting/releases/latest/download/$packageName"
}

function Get-ApplicationVersion([string]$folder) {
  $file = Join-Path $folder $applicationFileName
  if (-not (Test-Path -LiteralPath $file)) {
    throw "The application file '$file' does not exist."
  }

  $version = (Get-Item -LiteralPath $file).VersionInfo.ProductVersion
  if (-not $version) {
    return ""
  }

  # remove source revision, e.g. "2.1.0+abcdef"
  return ($version -split '\+')[0]
}

function ConvertTo-ApplicationVersion([string]$text) {
  $elements = $text -split '-', 2
  $main = $null
  if (-not [Version]::TryParse($elements[0], [ref]$main)) {
    return $null
  }

  $preRelease = ""
  if ($elements.Count -gt 1) {
    $preRelease = $elements[1]
  }

  return [PSCustomObject]@{ Main = $main; PreRelease = $preRelease }
}

function Compare-ApplicationVersion([string]$first, [string]$second) {
  # Compares versions like "2.1.0" or "2.1.0-beta1" in the same way as GithubReleaseExtensions.cs.
  # Returns -1 if the first version is older, 0 if both are equal, and 1 if the first version is newer.
  # Returns nothing if one of the versions cannot be parsed.
  $firstVersion = ConvertTo-ApplicationVersion $first
  $secondVersion = ConvertTo-ApplicationVersion $second
  if ($null -eq $firstVersion -or $null -eq $secondVersion) {
    return $null
  }

  $result = $firstVersion.Main.CompareTo($secondVersion.Main)
  if ($result -ne 0) {
    # different main parts, e.g. "3.0.0" is newer than "2.5.0"
    return [Math]::Sign($result)
  }

  # same main part, the pre-release parts decide (empty for the release)
  $firstPreRelease = $firstVersion.PreRelease
  $secondPreRelease = $secondVersion.PreRelease
  if ($firstPreRelease -ceq $secondPreRelease) {
    # both are the same pre-release or both are the release
    return 0
  }

  # the release is greater than any of its pre-releases
  if (-not $firstPreRelease) {
    # the first is the release, the second is one of its pre-releases
    return 1
  }

  if (-not $secondPreRelease) {
    # the first is a pre-release, the second is the release
    return -1
  }

  # compare numbers numerically, e.g. "beta10" is greater than "beta9"
  $firstMatch = [regex]::Match($firstPreRelease, '^(.*?)([0-9]+)$')
  $secondMatch = [regex]::Match($secondPreRelease, '^(.*?)([0-9]+)$')
  if ($firstMatch.Success -and $secondMatch.Success -and
    $firstMatch.Groups[1].Value -ceq $secondMatch.Groups[1].Value) {
    # same prefix, e.g. "beta", so the numbers decide
    return ([int]$firstMatch.Groups[2].Value).CompareTo([int]$secondMatch.Groups[2].Value)
  }

  # different prefixes, e.g. "alpha" is older than "beta", which is older than "rc"
  return [Math]::Sign([string]::CompareOrdinal($firstPreRelease, $secondPreRelease))
}

function Test-WriteAccess([string]$path) {
  try {
    if (-not (Test-Path -LiteralPath $path)) {
      $null = New-Item -ItemType Directory -Path $path -Force
    }

    $testFile = Join-Path $path ([System.IO.Path]::GetRandomFileName())
    $null = New-Item -ItemType File -Path $testFile -Force
    Remove-Item -LiteralPath $testFile -Force
    return $true
  } catch {
    return $false
  }
}

function Copy-Files([string]$source, [string]$destination) {
  Write-Log "Copying files from '$source' into '$destination'..."
  # retries handle files which are still locked shortly after the application exited
  $output = & robocopy.exe $source $destination /E /R:10 /W:1 /NP /NFL /NDL /NJH
  $robocopyExitCode = $LASTEXITCODE
  $output | Where-Object { $_ } | ForEach-Object { Write-Log $_ -logFileOnly }
  if ($robocopyExitCode -ge 8) {
    throw "Copying the files failed (robocopy exit code $robocopyExitCode)."
  }
}

function Install-Files([string]$source) {
  $needsElevation = -not (Test-WriteAccess $targetFolder)
  if (-not $needsElevation -and -not $forceInstallProcess) {
    Copy-Files $source $targetFolder
    return
  }

  # The installation process logs into a separate file which is copied into our log afterward.
  $installLogFile = [System.IO.Path]::ChangeExtension($logFile, ".install.log")
  Remove-Item -LiteralPath $installLogFile -ErrorAction SilentlyContinue

  # All values are passed as separate parameters, quoted for paths containing spaces.
  $arguments = @(
    "-NoProfile",
    "-NonInteractive",
    "-ExecutionPolicy Bypass",
    "-File `"$PSCommandPath`"",
    "-installOnly",
    "-stagingFolder `"$source`"",
    "-targetFolder `"$targetFolder`"",
    "-logFile `"$installLogFile`""
  ) -join " "
  $startParameters = @{
    FilePath = (Join-Path $PSHOME "powershell.exe")
    ArgumentList = $arguments
    WindowStyle = "Hidden"
    Wait = $true
    PassThru = $true
  }
  if ($needsElevation) {
    Write-Log "Installing in separate process as administrator..."
    $startParameters.Verb = "RunAs"
  } else {
    Write-Log "Installing in separate process..."
  }

  $process = Start-Process @startParameters

  if (Test-Path -LiteralPath $installLogFile) {
    Write-Log "----- log of installation process -----" -logFileOnly
    Get-Content -LiteralPath $installLogFile | ForEach-Object { Write-Log $_ -logFileOnly }
    Write-Log "----- end of log of installation process -----" -logFileOnly
  }

  if ($process.ExitCode -ne 0) {
    throw "The installation process failed with exit code $($process.ExitCode)."
  }
}

function Write-Status([bool]$success, [string]$message) {
  # The version of the package is known after extraction, the expected one may be not specified.
  $version = $expectedVersion
  if ($packageVersion) {
    $version = $packageVersion
  }

  $status = [ordered]@{
    Success = $success
    Version = $version
    Message = $message
    LogFile = $logFile
  }
  $encoding = New-Object System.Text.UTF8Encoding($false)
  [System.IO.File]::WriteAllText($statusFile, ($status | ConvertTo-Json), $encoding)
}

function Show-Error([string]$message) {
  $shell = New-Object -ComObject "WScript.Shell"
  $text = "$message`n`nFor details see log file:`n$logFile"
  $shell.Popup($text, 0, "SimpleAccounting update failed", 16) | Out-Null
}

# ----- dot-sourcing (e.g. by tests) defines the functions only -----
if ($MyInvocation.InvocationName -eq ".") {
  return
}

# ----- installation process (invoked by Install-Files) -----
if ($installOnly) {
  Start-Logging
  $exitCode = 0
  try {
    Copy-Files $stagingFolder $targetFolder
  } catch {
    Write-Log "ERROR: $($_.Exception.Message)"
    $exitCode = 1
  }

  exit $exitCode
}

# ----- main process -----
Start-Logging
$exitCode = 0
# The application is restarted only after it was exited.
# Otherwise, the still running application reports the failure itself.
$applicationExited = $false
$updated = $false
$workFolder = Join-Path $env:TEMP ("SimpleAccounting-Update-" + [System.IO.Path]::GetRandomFileName())
$packageVersion = ""
try {
  Remove-Item -LiteralPath $statusFile -ErrorAction SilentlyContinue

  $processIds = @()
  if ($processId -gt 0) {
    $processIds = @($processId)
  }
  if (-not $targetFolder) {
    $installation = Find-Installation
    $targetFolder = $installation.Folder
    $processIds = $installation.ProcessIds
  }

  $versionText = "the latest version"
  if ($expectedVersion) {
    $versionText = "version '$expectedVersion'"
  }
  Write-Log "Updating SimpleAccounting in '$targetFolder' to $versionText..."
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  # older systems do not enable TLS 1.2 by default, which is required by GitHub
  [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor
    [Net.SecurityProtocolType]::Tls12

  $packageFile = Join-Path $workFolder "package.zip"
  $packageFolder = Join-Path $workFolder "package"
  $null = New-Item -ItemType Directory -Path $packageFolder -Force

  if ($processIds.Count -gt 0) {
    Write-Log "Waiting for application (process $($processIds -join ', ')) to finish..."
    # The user may need to answer whether to save modified data.
    Wait-Process -Id $processIds -Timeout 300 -ErrorAction SilentlyContinue
    if (Get-Process -Id $processIds -ErrorAction SilentlyContinue) {
      throw "The application (process $($processIds -join ', ')) is still running."
    }
  }
  $applicationExited = $true

  if ($dryRun -eq 1) {
    Write-Log "Simulating download by packaging the current installation..."
    [System.IO.Compression.ZipFile]::CreateFromDirectory($targetFolder, $packageFile)
  } else {
    if (-not $assetUrl) {
      $assetUrl = Get-LatestPackageUrl $targetFolder
    }

    Write-Log "Download new release from '$assetUrl'..."
    Invoke-WebRequest -Uri $assetUrl -OutFile $packageFile -UseBasicParsing
  }

  Write-Log "Extracting package..."
  [System.IO.Compression.ZipFile]::ExtractToDirectory($packageFile, $packageFolder)

  $packageVersion = Get-ApplicationVersion $packageFolder
  Write-Log "The package contains version '$packageVersion'."
  if ($expectedVersion -and $packageVersion -ne $expectedVersion) {
    throw "The package contains version '$packageVersion' instead of the expected version '$expectedVersion'."
  }

  # Without expected version (e.g. latest release), an older or the same version must not be installed.
  # The installation may be up to date already or contain a newer pre-release.
  # If the version of the installation is unknown, the package is installed.
  $comparison = $null
  if (-not $expectedVersion -and $dryRun -ne 1 -and
    (Test-Path -LiteralPath (Join-Path $targetFolder $applicationFileName))) {
    $previousVersion = Get-ApplicationVersion $targetFolder
    $comparison = Compare-ApplicationVersion $packageVersion $previousVersion
  }

  if ($null -ne $comparison -and $comparison -le 0) {
    Write-Log "The installed version '$previousVersion' is up to date, nothing to update."
  } else {
    Install-Files $packageFolder

    $installedVersion = Get-ApplicationVersion $targetFolder
    if ($installedVersion -ne $packageVersion) {
      throw "After installation, the application has version '$installedVersion' instead of '$packageVersion'."
    }

    $updated = $true
    Write-Log "Update to version '$installedVersion' succeeded."
    Write-Status $true ""
  }
} catch {
  $exitCode = 1
  $errorMessage = $_.Exception.Message
  Write-Log "ERROR: $errorMessage"
  Write-Log $_.ScriptStackTrace -logFileOnly
  try {
    Write-Status $false $errorMessage
  } catch {
    Write-Log "Writing status file '$statusFile' failed: $($_.Exception.Message)"
  }
} finally {
  Remove-Item -LiteralPath $workFolder -Recurse -Force -ErrorAction SilentlyContinue
}

if ($applicationExited -and -not $noRestart) {
  Write-Log "Re-starting application..."
  try {
    # The application reports the result of the update based on the status file.
    Start-Process -FilePath (Join-Path $targetFolder $applicationFileName) -WorkingDirectory $targetFolder
  } catch {
    Write-Log "ERROR: Re-starting application failed: $($_.Exception.Message)"
    if ($exitCode -ne 0) {
      Show-Error $errorMessage
    } elseif ($updated) {
      Show-Error "The application was updated, but could not be started: $($_.Exception.Message)"
    } else {
      Show-Error "The application could not be started: $($_.Exception.Message)"
    }
  }
}

exit $exitCode
