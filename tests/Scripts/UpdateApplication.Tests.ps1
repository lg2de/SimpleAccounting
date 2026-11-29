<#
  Pester tests for src/SimpleAccounting/Scripts/UpdateApplication.ps1.
  The script is executed in the test process to measure the code coverage.
  Run all script tests with code coverage using Invoke-ScriptTests.ps1.
#>

BeforeAll {
  $script:scriptPath = (Resolve-Path (Join-Path $PSScriptRoot "..\..\src\SimpleAccounting\Scripts\UpdateApplication.ps1")).Path

  # Any executable with version information can be used as application.
  # The copy is required, because the version of system files is read from separate MUI resources.
  $script:referenceApplication = Join-Path $TestDrive "reference.exe"
  Copy-Item -LiteralPath (Join-Path $env:SystemRoot "System32\cmd.exe") -Destination $referenceApplication
  $script:referenceVersion = ((Get-Item $referenceApplication).VersionInfo.ProductVersion -split '\+')[0]

  Add-Type -AssemblyName System.IO.Compression.FileSystem

  function New-Package {
    param(
      [string]$applicationSource = $referenceApplication,
      [string]$applicationContent
    )

    $content = Join-Path $workFolder ("content-" + [System.IO.Path]::GetRandomFileName())
    $null = New-Item -ItemType Directory -Path (Join-Path $content "sub") -Force
    $applicationFile = Join-Path $content "SimpleAccounting.exe"
    if ($applicationContent) {
      Set-Content -LiteralPath $applicationFile -Value $applicationContent
    } elseif ($applicationSource) {
      Copy-Item -LiteralPath $applicationSource -Destination $applicationFile
    }
    Set-Content -LiteralPath (Join-Path $content "new.txt") -Value "new"
    Set-Content -LiteralPath (Join-Path $content "sub\nested.txt") -Value "nested"

    $package = Join-Path $workFolder ("package-" + [System.IO.Path]::GetRandomFileName() + ".zip")
    [System.IO.Compression.ZipFile]::CreateFromDirectory($content, $package)
    return ([Uri]$package).AbsoluteUri
  }

  function Invoke-Update([hashtable]$parameters = @{}) {
    $arguments = @{
      targetFolder = $targetFolder
      processId = $exitedProcessId
      statusFile = $statusFile
      logFile = $logFile
      noRestart = $true
    }
    foreach ($key in $parameters.Keys) {
      $arguments[$key] = $parameters[$key]
    }

    # the console output (information stream) is captured to verify what the user sees
    $script:consoleOutput = & $scriptPath @arguments 6>&1 | Out-String
    return $LASTEXITCODE
  }

  function Get-Status {
    $statusFile | Should -Exist -Because "the script should always write the status file"
    return Get-Content -LiteralPath $statusFile -Raw | ConvertFrom-Json
  }

  function Get-Log {
    return Get-Content -LiteralPath $logFile -Raw
  }

  function Get-TargetContent([string]$name) {
    return (Get-Content -LiteralPath (Join-Path $targetFolder $name) -Raw).Trim()
  }

  function Get-StagingFolderArgument([string]$arguments) {
    if ($arguments -notmatch '-stagingFolder "([^"]+)"') {
      throw "Argument -stagingFolder not found in: $arguments"
    }

    return $Matches[1]
  }

  function New-PopupShell {
    $shell = New-Object PSObject
    $shell | Add-Member -MemberType ScriptMethod -Name Popup -Value {
      param($text, $wait, $title, $type)
      $global:UpdateTestPopupText = $text
      return 1
    }
    return $shell
  }

  function New-ApplicationProcess(
    [string]$folder, [int]$id = $exitedProcessId, [IntPtr]$mainWindowHandle = [IntPtr]::Zero) {
    $process = [PSCustomObject]@{
      Id = $id
      Path = Join-Path $folder "SimpleAccounting.exe"
      MainWindowHandle = $mainWindowHandle
    }
    $process | Add-Member -MemberType ScriptMethod -Name CloseMainWindow -Value {
      $global:UpdateTestClosedProcesses += @($this.Id)
      return $true
    }
    return $process
  }

  # runs the script without target folder and process ID, like the one-liner on the web page
  function Invoke-AutomaticUpdate([hashtable]$parameters = @{}) {
    $arguments = @{ statusFile = $statusFile; logFile = $logFile; noRestart = $true }
    foreach ($key in $parameters.Keys) {
      $arguments[$key] = $parameters[$key]
    }

    $null = & $scriptPath @arguments
    return $LASTEXITCODE
  }
}

Describe "UpdateApplication.ps1" {
  BeforeEach {
    $script:workFolder = Join-Path $TestDrive ([System.IO.Path]::GetRandomFileName())
    # folder names with spaces are the typical installation scenario ("Program Files")
    $script:targetFolder = Join-Path $workFolder "Program Files\Simple Accounting"
    $null = New-Item -ItemType Directory -Path $targetFolder -Force
    Set-Content -LiteralPath (Join-Path $targetFolder "SimpleAccounting.exe") -Value "old application"
    Set-Content -LiteralPath (Join-Path $targetFolder "old.txt") -Value "old"
    $script:statusFile = Join-Path $workFolder "status.json"
    $script:logFile = Join-Path $workFolder "update.log"

    # use a process which has already exited as "application" to wait for
    $process = Start-Process -FilePath "cmd.exe" -ArgumentList "/c exit 0" -WindowStyle Hidden -PassThru
    $process.WaitForExit()
    $script:exitedProcessId = $process.Id

    $global:UpdateTestPopupText = $null
    $global:UpdateTestClosedProcesses = @()
  }

  AfterAll {
    Remove-Variable -Name UpdateTestPopupText -Scope Global -ErrorAction SilentlyContinue
    Remove-Variable -Name UpdateTestClosedProcesses -Scope Global -ErrorAction SilentlyContinue
  }

  Context "update" {
    It "installs the package into folder with spaces and reports success" {
      $package = New-Package

      $exitCode = Invoke-Update @{ assetUrl = $package; expectedVersion = $referenceVersion }

      $status = Get-Status
      $status.Success | Should -BeTrue -Because $status.Message
      $status.Version | Should -Be $referenceVersion
      $status.LogFile | Should -Be $logFile
      $exitCode | Should -Be 0
      Get-TargetContent "new.txt" | Should -Be "new"
      Get-TargetContent "sub\nested.txt" | Should -Be "nested"
      Get-TargetContent "old.txt" | Should -Be "old" -Because "existing files are not removed"
      (Get-Item (Join-Path $targetFolder "SimpleAccounting.exe")).VersionInfo.ProductVersion |
        Should -BeLike "$referenceVersion*"
      Get-Log | Should -Match "Download new release"
      Get-Log | Should -Match "succeeded"
      $consoleOutput | Should -Match "succeeded"
      # robocopy prints separator lines
      Get-Log | Should -Match "-{20,}"
      $consoleOutput | Should -Not -Match "-{20,}" -Because "the output of robocopy is written into the log file only"
    }

    It "fails without changes if the package contains unexpected version" {
      $package = New-Package

      $exitCode = Invoke-Update @{ assetUrl = $package; expectedVersion = "99.9.9" }

      $status = Get-Status
      $status.Success | Should -BeFalse
      $status.Message | Should -Match "99\.9\.9"
      $exitCode | Should -Be 1
      Get-TargetContent "SimpleAccounting.exe" | Should -Be "old application"
      Join-Path $targetFolder "new.txt" | Should -Not -Exist
      $consoleOutput | Should -Match "ERROR: The package contains version"
      Get-Log | Should -Match "<ScriptBlock>"
      $consoleOutput | Should -Not -Match "<ScriptBlock>" -Because "the stack trace is written into the log file only"
    }

    It "fails without changes if the download fails" {
      $missingPackage = ([Uri](Join-Path $workFolder "missing.zip")).AbsoluteUri

      $exitCode = Invoke-Update @{ assetUrl = $missingPackage; expectedVersion = $referenceVersion }

      $status = Get-Status
      $status.Success | Should -BeFalse
      $status.Message | Should -Not -BeNullOrEmpty
      $exitCode | Should -Be 1
      Get-TargetContent "SimpleAccounting.exe" | Should -Be "old application"
      Get-Log | Should -Match ([regex]::Escape("ERROR: $($status.Message)"))
    }

    It "fails without changes if the package is invalid" {
      $invalidPackage = Join-Path $workFolder "invalid.zip"
      Set-Content -LiteralPath $invalidPackage -Value "this is not a zip file"

      $exitCode = Invoke-Update @{
        assetUrl = ([Uri]$invalidPackage).AbsoluteUri; expectedVersion = $referenceVersion
      }

      (Get-Status).Success | Should -BeFalse
      $exitCode | Should -Be 1
      Get-TargetContent "SimpleAccounting.exe" | Should -Be "old application"
    }

    It "fails without changes if the package does not contain the application" {
      $package = New-Package -applicationSource ""

      $exitCode = Invoke-Update @{ assetUrl = $package; expectedVersion = $referenceVersion }

      (Get-Status).Message | Should -Match "SimpleAccounting\.exe' does not exist"
      $exitCode | Should -Be 1
      Join-Path $targetFolder "new.txt" | Should -Not -Exist
    }

    It "accepts application without version information if no version is expected" {
      $package = New-Package -applicationContent "new application"

      $exitCode = Invoke-Update @{ assetUrl = $package }

      (Get-Status).Success | Should -BeTrue
      $exitCode | Should -Be 0
      Get-TargetContent "SimpleAccounting.exe" | Should -Be "new application"
    }

    It "creates the target folder if it does not exist" {
      $package = New-Package
      $script:targetFolder = Join-Path $workFolder "new installation"

      $exitCode = Invoke-Update @{ assetUrl = $package; expectedVersion = $referenceVersion }

      (Get-Status).Success | Should -BeTrue
      $exitCode | Should -Be 0
      Get-TargetContent "new.txt" | Should -Be "new"
    }

    It "re-installs the current installation in dry run" {
      Copy-Item -LiteralPath $referenceApplication -Destination (Join-Path $targetFolder "SimpleAccounting.exe")

      $exitCode = Invoke-Update @{ dryRun = 1; expectedVersion = $referenceVersion }

      (Get-Status).Success | Should -BeTrue
      $exitCode | Should -Be 0
      Get-TargetContent "old.txt" | Should -Be "old"
      Get-Log | Should -Match "Simulating download"
    }
  }

  Context "separate installation process" {
    It "installs in separate process if enforced" {
      $package = New-Package
      Mock Start-Process {
        # simulate the installation process: copy the files and write the log
        Copy-Item -Path (Join-Path (Get-StagingFolderArgument $ArgumentList) "*") -Destination $targetFolder -Recurse -Force
        Set-Content -LiteralPath ([System.IO.Path]::ChangeExtension($logFile, ".install.log")) -Value "installation log"
        [PSCustomObject]@{ ExitCode = 0 }
      }

      $exitCode = Invoke-Update @{
        assetUrl = $package; expectedVersion = $referenceVersion; forceInstallProcess = $true
      }

      (Get-Status).Success | Should -BeTrue
      $exitCode | Should -Be 0
      Get-TargetContent "new.txt" | Should -Be "new"
      Get-Log | Should -Match "installation log"
      $consoleOutput | Should -Not -Match "installation log" -Because "details are written into the log file only"
      Should -Invoke Start-Process -Times 1 -Exactly -ParameterFilter {
        $arguments = $ArgumentList -join " "
        $FilePath -like "*powershell.exe" -and
        -not $Verb -and
        $arguments.Contains("-installOnly") -and
        $arguments.Contains("-File `"$scriptPath`"") -and
        $arguments.Contains("-targetFolder `"$targetFolder`"")
      }
    }

    It "fails if the separate installation process did not install the files" {
      $package = New-Package
      Mock Start-Process { [PSCustomObject]@{ ExitCode = 0 } }

      $exitCode = Invoke-Update @{
        assetUrl = $package; expectedVersion = $referenceVersion; forceInstallProcess = $true
      }

      (Get-Status).Message | Should -Match "After installation, the application has version ''"
      $exitCode | Should -Be 1
    }

    It "fails if the separate installation process fails" {
      $package = New-Package
      Mock Start-Process { [PSCustomObject]@{ ExitCode = 1 } }

      $exitCode = Invoke-Update @{
        assetUrl = $package; expectedVersion = $referenceVersion; forceInstallProcess = $true
      }

      (Get-Status).Message | Should -Match "installation process failed with exit code 1"
      $exitCode | Should -Be 1
    }

    It "installs as administrator if the target folder is not writable" {
      $package = New-Package
      Mock Start-Process { [PSCustomObject]@{ ExitCode = 1 } }
      $sid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
      $null = & icacls.exe $targetFolder /deny "*${sid}:(OI)(CI)(W)"
      try {
        $exitCode = Invoke-Update @{ assetUrl = $package; expectedVersion = $referenceVersion }
      } finally {
        $null = & icacls.exe $targetFolder /remove:d "*$sid"
      }

      $exitCode | Should -Be 1
      Get-Log | Should -Match "as administrator"
      Should -Invoke Start-Process -Times 1 -Exactly -ParameterFilter { $Verb -eq "RunAs" }
    }

    It "copies the files in installation process" {
      $stagingFolder = Join-Path $workFolder "staging"
      $null = New-Item -ItemType Directory -Path $stagingFolder
      Set-Content -LiteralPath (Join-Path $stagingFolder "new.txt") -Value "new"

      $null = & $scriptPath -installOnly -stagingFolder $stagingFolder -targetFolder $targetFolder -logFile $logFile

      $LASTEXITCODE | Should -Be 0
      Get-TargetContent "new.txt" | Should -Be "new"
      Get-Log | Should -Match "Copying files"
    }

    It "fails in installation process if copying fails" {
      $missingFolder = Join-Path $workFolder "missing"

      $null = & $scriptPath -installOnly -stagingFolder $missingFolder -targetFolder $targetFolder -logFile $logFile

      $LASTEXITCODE | Should -Be 1
      Get-Log | Should -Match "ERROR: Copying the files failed"
    }
  }

  Context "application process" {
    It "fails without restart if the application is still running" {
      $package = New-Package
      Mock Wait-Process { }
      Mock Start-Process { }

      $exitCode = Invoke-Update @{
        assetUrl = $package; expectedVersion = $referenceVersion; processId = $PID; noRestart = $false
      }

      (Get-Status).Message | Should -Match "still running"
      $exitCode | Should -Be 1
      Get-TargetContent "SimpleAccounting.exe" | Should -Be "old application"
      Should -Invoke Start-Process -Times 0 -Exactly
    }

    It "restarts the application after successful update" {
      $package = New-Package
      Mock Start-Process { }

      $exitCode = Invoke-Update @{ assetUrl = $package; expectedVersion = $referenceVersion; noRestart = $false }

      $exitCode | Should -Be 0
      Should -Invoke Start-Process -Times 1 -Exactly -ParameterFilter {
        $FilePath -eq (Join-Path $targetFolder "SimpleAccounting.exe") -and $WorkingDirectory -eq $targetFolder
      }
    }

    It "restarts the old application after failed update" {
      $package = New-Package
      Mock Start-Process { }

      $exitCode = Invoke-Update @{ assetUrl = $package; expectedVersion = "99.9.9"; noRestart = $false }

      $exitCode | Should -Be 1
      Should -Invoke Start-Process -Times 1 -Exactly
    }

    It "shows error if the application cannot be restarted after successful update" {
      $package = New-Package
      Mock Start-Process { throw "cannot start" }
      Mock New-Object { New-PopupShell } -ParameterFilter { $ComObject -eq "WScript.Shell" }

      $exitCode = Invoke-Update @{ assetUrl = $package; expectedVersion = $referenceVersion; noRestart = $false }

      $exitCode | Should -Be 0
      $global:UpdateTestPopupText | Should -Match "updated, but could not be started: cannot start"
      $global:UpdateTestPopupText | Should -Match ([regex]::Escape($logFile))
    }

    It "shows error if the application cannot be restarted after failed update" {
      $package = New-Package
      Mock Start-Process { throw "cannot start" }
      Mock New-Object { New-PopupShell } -ParameterFilter { $ComObject -eq "WScript.Shell" }

      $exitCode = Invoke-Update @{ assetUrl = $package; expectedVersion = "99.9.9"; noRestart = $false }

      $exitCode | Should -Be 1
      $global:UpdateTestPopupText | Should -Match "99\.9\.9"
    }

    It "shows error if the application cannot be restarted although it is up to date" {
      Copy-Item -LiteralPath $referenceApplication -Destination (Join-Path $targetFolder "SimpleAccounting.exe")
      $package = New-Package
      Mock Start-Process { throw "cannot start" }
      Mock New-Object { New-PopupShell } -ParameterFilter { $ComObject -eq "WScript.Shell" }

      $exitCode = Invoke-Update @{ assetUrl = $package; noRestart = $false }

      $exitCode | Should -Be 0
      $global:UpdateTestPopupText | Should -Match "could not be started: cannot start"
      $global:UpdateTestPopupText | Should -Not -Match "updated" -Because "nothing was updated"
    }
  }

  Context "automatic detection" {
    It "updates the installation of the running application after closing it" {
      # the parameter of the script hides $targetFolder in mocks
      $installationFolder = $targetFolder
      $package = New-Package
      Mock Get-Process { New-ApplicationProcess $installationFolder } -ParameterFilter { $Name -eq "SimpleAccounting" }

      $exitCode = Invoke-AutomaticUpdate @{ assetUrl = $package }

      (Get-Status).Success | Should -BeTrue -Because (Get-Status).Message
      $exitCode | Should -Be 0
      Get-TargetContent "new.txt" | Should -Be "new"
      $global:UpdateTestClosedProcesses | Should -Be @($exitedProcessId)
      Get-Log | Should -Match "Found running application"
    }

    It "restores the minimized application window before asking it to close" {
      # A separate process with a real minimized window represents the application.
      $windowScript = "Add-Type -AssemblyName System.Windows.Forms; `$f = New-Object Windows.Forms.Form; " +
        "`$f.Text = 'SimpleAccounting test'; `$f.WindowState = 'Minimized'; `$f.ShowDialog()"
      $windowProcess = Start-Process -FilePath (Join-Path $PSHOME "powershell.exe") -PassThru `
        -ArgumentList "-NoProfile -WindowStyle Hidden -Command `"$windowScript`""
      try {
        for ($i = 0; $i -lt 100 -and $windowProcess.MainWindowHandle -eq [IntPtr]::Zero; $i++) {
          Start-Sleep -Milliseconds 100
          $windowProcess.Refresh()
        }
        if ($windowProcess.MainWindowHandle -eq [IntPtr]::Zero) {
          Set-ItResult -Skipped -Because "windows cannot be created in this environment"
          return
        }

        $package = New-Package
        # the parameter of the script hides $targetFolder in mocks
        $installationFolder = $targetFolder
        $windowHandle = $windowProcess.MainWindowHandle
        Mock Get-Process {
          New-ApplicationProcess $installationFolder -mainWindowHandle $windowHandle
        } -ParameterFilter { $Name -eq "SimpleAccounting" }

        $exitCode = Invoke-AutomaticUpdate @{ assetUrl = $package }

        $exitCode | Should -Be 0
        $global:UpdateTestClosedProcesses | Should -Be @($exitedProcessId)
        # the type is defined by the script
        [SimpleAccountingUpdate.User32]::IsIconic($windowHandle) | Should -BeFalse
      } finally {
        Stop-Process -Id $windowProcess.Id -Force -ErrorAction SilentlyContinue
      }
    }

    It "closes all running applications of the same installation" {
      # the parameter of the script hides $targetFolder in mocks
      $installationFolder = $targetFolder
      $package = New-Package
      $otherProcess = Start-Process -FilePath "cmd.exe" -ArgumentList "/c exit 0" -WindowStyle Hidden -PassThru
      $otherProcess.WaitForExit()
      Mock Get-Process {
        New-ApplicationProcess $installationFolder
        New-ApplicationProcess $installationFolder $otherProcess.Id
      } -ParameterFilter { $Name -eq "SimpleAccounting" }

      $exitCode = Invoke-AutomaticUpdate @{ assetUrl = $package }

      $exitCode | Should -Be 0
      $global:UpdateTestClosedProcesses | Should -Be @($exitedProcessId, $otherProcess.Id)
    }

    It "fails without changes if applications of different installations are running" {
      # the parameter of the script hides $targetFolder in mocks
      $installationFolder = $targetFolder
      $package = New-Package
      $otherFolder = Join-Path $workFolder "other"
      Mock Get-Process {
        New-ApplicationProcess $installationFolder
        New-ApplicationProcess $otherFolder
      } -ParameterFilter { $Name -eq "SimpleAccounting" }

      $exitCode = Invoke-AutomaticUpdate @{ assetUrl = $package }

      (Get-Status).Message | Should -Match "Several installations"
      $exitCode | Should -Be 1
      $global:UpdateTestClosedProcesses | Should -BeNullOrEmpty
      Join-Path $targetFolder "new.txt" | Should -Not -Exist
    }

    It "updates the installation in the current folder if the application is not running" {
      $package = New-Package
      Mock Get-Process { } -ParameterFilter { $Name -eq "SimpleAccounting" }

      Push-Location -LiteralPath $targetFolder
      try {
        $exitCode = Invoke-AutomaticUpdate @{ assetUrl = $package }
      } finally {
        Pop-Location
      }

      (Get-Status).Success | Should -BeTrue
      $exitCode | Should -Be 0
      Get-TargetContent "new.txt" | Should -Be "new"
      Get-Log | Should -Match "Found application in current folder"
    }

    It "fails if no installation is found" {
      Mock Get-Process { } -ParameterFilter { $Name -eq "SimpleAccounting" }
      Mock Start-Process { }

      Push-Location -LiteralPath $workFolder
      try {
        $exitCode = Invoke-AutomaticUpdate @{ noRestart = $false }
      } finally {
        Pop-Location
      }

      (Get-Status).Message | Should -Match "No installation of SimpleAccounting found"
      $exitCode | Should -Be 1
      Should -Invoke Start-Process -Times 0 -Exactly
    }

    It "downloads latest self-contained package for self-contained installation" {
      $packagePath = ([Uri](New-Package)).LocalPath
      Set-Content -LiteralPath (Join-Path $targetFolder "coreclr.dll") -Value "runtime"
      Mock Invoke-WebRequest { Copy-Item -LiteralPath $packagePath -Destination $OutFile }

      $exitCode = Invoke-Update

      $exitCode | Should -Be 0
      Should -Invoke Invoke-WebRequest -Times 1 -Exactly -ParameterFilter {
        $Uri -eq "https://github.com/lg2de/SimpleAccounting/releases/latest/download/SimpleAccounting-self-contained.zip"
      }
    }

    It "downloads latest small package for framework-dependent installation" {
      $packagePath = ([Uri](New-Package)).LocalPath
      Mock Invoke-WebRequest { Copy-Item -LiteralPath $packagePath -Destination $OutFile }

      $exitCode = Invoke-Update

      $exitCode | Should -Be 0
      Should -Invoke Invoke-WebRequest -Times 1 -Exactly -ParameterFilter {
        $Uri -eq "https://github.com/lg2de/SimpleAccounting/releases/latest/download/SimpleAccounting.zip"
      }
    }

    It "installs the package and reports its version if no version is expected and the installed one is unknown" {
      # the version of the application in the target folder is not available
      $package = New-Package

      $exitCode = Invoke-Update @{ assetUrl = $package }

      $exitCode | Should -Be 0
      Get-TargetContent "new.txt" | Should -Be "new"
      (Get-Status).Version | Should -Be $referenceVersion
    }

    It "does not install the package if the installed version is up to date" {
      # e.g. the latest release is installed already or a newer pre-release is installed
      Copy-Item -LiteralPath $referenceApplication -Destination (Join-Path $targetFolder "SimpleAccounting.exe")
      $package = New-Package

      $exitCode = Invoke-Update @{ assetUrl = $package }

      $exitCode | Should -Be 0
      Join-Path $targetFolder "new.txt" | Should -Not -Exist
      $statusFile | Should -Not -Exist -Because "there is no update to be reported"
      $consoleOutput | Should -Match "is up to date"
    }
  }

  Context "defaults" {
    It "uses status file and log file in temporary folder as expected by the application" {
      $package = New-Package
      $originalTemp = $env:TEMP
      $env:TEMP = $workFolder
      try {
        $null = & $scriptPath -targetFolder $targetFolder -assetUrl $package -noRestart
      } finally {
        $env:TEMP = $originalTemp
      }

      $LASTEXITCODE | Should -Be 0
      Join-Path $workFolder "SimpleAccounting-UpdateStatus.json" | Should -Exist
      Join-Path $workFolder "SimpleAccounting-Update.log" | Should -Exist
    }
  }

  Context "robustness" {
    It "updates even if the log file cannot be written" {
      $package = New-Package
      # a directory cannot be used as log file
      $script:logFile = Join-Path $workFolder "log-directory"
      $null = New-Item -ItemType Directory -Path $logFile

      $exitCode = Invoke-Update @{ assetUrl = $package; expectedVersion = $referenceVersion }

      (Get-Status).Success | Should -BeTrue
      $exitCode | Should -Be 0
    }

    It "fails if the status file cannot be written" {
      $package = New-Package
      $script:statusFile = Join-Path $workFolder "missing-folder\status.json"

      $exitCode = Invoke-Update @{ assetUrl = $package; expectedVersion = $referenceVersion }

      $exitCode | Should -Be 1
      Get-Log | Should -Match "Writing status file .* failed"
    }
  }
}

Describe "Compare-ApplicationVersion" {
  BeforeAll {
    # dot-sourcing defines the functions of the script without executing it
    . $scriptPath
  }

  It "compares '<first>' with '<second>' as <expected>" -TestCases @(
    @{ first = "3.0.0"; second = "2.5.0"; expected = 1 }
    @{ first = "2.5.0"; second = "3.0.0"; expected = -1 }
    @{ first = "3.0.0"; second = "3.0.0"; expected = 0 }
    @{ first = "3.10.0"; second = "3.9.0"; expected = 1 }
    @{ first = "3.0.0"; second = "3.0.0-beta1"; expected = 1 }
    @{ first = "3.0.0-beta1"; second = "3.0.0"; expected = -1 }
    @{ first = "3.0.0-beta1"; second = "3.0.0-beta1"; expected = 0 }
    @{ first = "3.0.0-beta10"; second = "3.0.0-beta9"; expected = 1 }
    @{ first = "3.0.0-alpha2"; second = "3.0.0-beta1"; expected = -1 }
    @{ first = "3.0.0-beta"; second = "3.0.0-rc"; expected = -1 }
  ) {
    Compare-ApplicationVersion $first $second | Should -Be $expected
  }

  It "cannot compare '<first>' with '<second>'" -TestCases @(
    @{ first = "DEVEL"; second = "3.0.0" }
    @{ first = "3.0.0"; second = "" }
  ) {
    Compare-ApplicationVersion $first $second | Should -BeNullOrEmpty
  }
}
