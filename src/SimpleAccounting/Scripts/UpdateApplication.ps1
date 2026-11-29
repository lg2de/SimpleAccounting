<#
  Updates an installation of SimpleAccounting.
  The script is started by the application (see ApplicationUpdate.cs).

  Steps:
  1. wait for the application to exit
  2. download the package (or package the current installation for a dry run)
  3. extract the package into a staging folder and verify the contained version
  4. copy the files into the installation folder (in a separate elevated process if required)
  5. verify the installed version
  6. write the result into the status file which is evaluated by the application on next start
  7. restart the application

  Everything is logged into the log file.
#>
param (
  [Parameter(Mandatory=$true)][string]$targetFolder,
  [string]$assetUrl,
  [int]$processId,
  [string]$expectedVersion,
  [string]$statusFile = (Join-Path $env:TEMP "SimpleAccounting-UpdateStatus.json"),
  [string]$logFile = (Join-Path $env:TEMP "SimpleAccounting-Update.log"),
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
$ProgressPreference = "SilentlyContinue" # progress bar slows down downloads significantly
$applicationFileName = "SimpleAccounting.exe"

function Start-Logging {
  try {
    Start-Transcript -LiteralPath $logFile -Force | Out-Null
  } catch {
    Write-Host "Logging into '$logFile' failed: $($_.Exception.Message)"
  }
}

function Stop-Logging {
  try {
    Stop-Transcript | Out-Null
  } catch {
    # logging was not started
  }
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
  Write-Host "Copying files from '$source' into '$destination'..."
  # retries handle files which are still locked shortly after the application exited
  $output = & robocopy.exe $source $destination /E /R:10 /W:1 /NP /NFL /NDL /NJH
  $robocopyExitCode = $LASTEXITCODE
  $output | ForEach-Object { Write-Host $_ }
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
    Write-Host "Installing in separate process as administrator..."
    $startParameters.Verb = "RunAs"
  } else {
    Write-Host "Installing in separate process..."
  }

  $process = Start-Process @startParameters

  if (Test-Path -LiteralPath $installLogFile) {
    Write-Host "----- log of installation process -----"
    Get-Content -LiteralPath $installLogFile | ForEach-Object { Write-Host $_ }
    Write-Host "----- end of log of installation process -----"
  }

  if ($process.ExitCode -ne 0) {
    throw "The installation process failed with exit code $($process.ExitCode)."
  }
}

function Write-Status([bool]$success, [string]$message) {
  $status = [ordered]@{
    Success = $success
    Version = $expectedVersion
    Message = $message
    LogFile = $logFile
  }
  $encoding = New-Object System.Text.UTF8Encoding($false)
  [System.IO.File]::WriteAllText($statusFile, ($status | ConvertTo-Json), $encoding)
}

function Show-Error([string]$message) {
  $shell = New-Object -ComObject "WScript.Shell"
  $text = "$message`n`nDetails see log file:`n$logFile"
  $shell.Popup($text, 0, "SimpleAccounting update failed", 16) | Out-Null
}

# ----- installation process (invoked by Install-Files) -----
if ($installOnly) {
  Start-Logging
  $exitCode = 0
  try {
    Copy-Files $stagingFolder $targetFolder
  } catch {
    Write-Host "ERROR: $($_.Exception.Message)"
    $exitCode = 1
  } finally {
    Stop-Logging
  }

  exit $exitCode
}

# ----- main process -----
Start-Logging
$exitCode = 0
# The application is restarted only after it was exited.
# Otherwise, the still running application reports the failure itself.
$applicationExited = $false
$workFolder = Join-Path $env:TEMP ("SimpleAccounting-Update-" + [System.IO.Path]::GetRandomFileName())
try {
  Write-Host "Updating SimpleAccounting in '$targetFolder' to version '$expectedVersion'..."
  Write-Host "PowerShell version $($PSVersionTable.PSVersion)"
  Add-Type -AssemblyName System.IO.Compression.FileSystem

  Remove-Item -LiteralPath $statusFile -ErrorAction SilentlyContinue
  $packageFile = Join-Path $workFolder "package.zip"
  $packageFolder = Join-Path $workFolder "package"
  $null = New-Item -ItemType Directory -Path $packageFolder -Force

  if ($processId -gt 0) {
    Write-Host "Waiting for application (process $processId) to finish..."
    Wait-Process -Id $processId -Timeout 120 -ErrorAction SilentlyContinue
    if (Get-Process -Id $processId -ErrorAction SilentlyContinue) {
      throw "The application (process $processId) is still running."
    }
  }
  $applicationExited = $true

  if ($dryRun -eq 1) {
    Write-Host "Simulating download by packaging the current installation..."
    [System.IO.Compression.ZipFile]::CreateFromDirectory($targetFolder, $packageFile)
  } else {
    Write-Host "Download new release from '$assetUrl'..."
    Invoke-WebRequest -Uri $assetUrl -OutFile $packageFile -UseBasicParsing
  }

  Write-Host "Extracting package..."
  [System.IO.Compression.ZipFile]::ExtractToDirectory($packageFile, $packageFolder)

  $packageVersion = Get-ApplicationVersion $packageFolder
  Write-Host "The package contains version '$packageVersion'."
  if ($expectedVersion -and $packageVersion -ne $expectedVersion) {
    throw "The package contains version '$packageVersion' instead of the expected version '$expectedVersion'."
  }

  Install-Files $packageFolder

  $installedVersion = Get-ApplicationVersion $targetFolder
  if ($installedVersion -ne $packageVersion) {
    throw "After installation, the application has version '$installedVersion' instead of '$packageVersion'."
  }

  Write-Host "Update to version '$installedVersion' succeeded."
  Write-Status $true ""
} catch {
  $exitCode = 1
  $errorMessage = $_.Exception.Message
  Write-Host "ERROR: $errorMessage"
  Write-Host $_.ScriptStackTrace
  try {
    Write-Status $false $errorMessage
  } catch {
    Write-Host "Writing status file '$statusFile' failed: $($_.Exception.Message)"
  }
} finally {
  Remove-Item -LiteralPath $workFolder -Recurse -Force -ErrorAction SilentlyContinue
}

if ($applicationExited -and -not $noRestart) {
  Write-Host "Re-starting application..."
  try {
    # The application reports the result of the update based on the status file.
    Start-Process -FilePath (Join-Path $targetFolder $applicationFileName) -WorkingDirectory $targetFolder
  } catch {
    Write-Host "ERROR: Re-starting application failed: $($_.Exception.Message)"
    Stop-Logging
    if ($exitCode -eq 0) {
      Show-Error "The application was updated, but could not be started: $($_.Exception.Message)"
    } else {
      Show-Error $errorMessage
    }
  }
}

Stop-Logging
exit $exitCode
