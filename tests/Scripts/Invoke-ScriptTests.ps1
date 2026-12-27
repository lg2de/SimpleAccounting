<#
  Runs the Pester tests for the PowerShell scripts of the application
  and writes the code coverage in SonarQube generic coverage format.

  The scripts are executed by Windows PowerShell in production,
  so the tests should be run with Windows PowerShell, too:
    powershell.exe -NoProfile -File tests\Scripts\Invoke-ScriptTests.ps1
#>
param (
  # path of the coverage report in SonarQube generic format, relative to the repository root
  [string]$coverageFile = "script-coverage.xml"
)

$ErrorActionPreference = "Stop"
$minimumPesterVersion = [Version]"5.5.0"
$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path

if (-not (Get-Module -ListAvailable -Name Pester | Where-Object { $_.Version -ge $minimumPesterVersion })) {
  Write-Information "Installing Pester $minimumPesterVersion or later..." -InformationAction Continue
  $null = Install-PackageProvider -Name NuGet -MinimumVersion 2.8.5.201 -Scope CurrentUser -Force
  Install-Module -Name Pester -MinimumVersion $minimumPesterVersion -Scope CurrentUser -Force -SkipPublisherCheck
}
Import-Module -Name Pester -MinimumVersion $minimumPesterVersion

$scripts = Get-ChildItem -Path (Join-Path $repositoryRoot "src") -Filter "*.ps1" -Recurse |
  Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' } |
  ForEach-Object { $_.FullName }

$configuration = New-PesterConfiguration
$configuration.Run.Path = $PSScriptRoot
$configuration.Run.PassThru = $true
$configuration.Output.Verbosity = "Detailed"
$configuration.CodeCoverage.Enabled = $true
$configuration.CodeCoverage.Path = $scripts
# The JaCoCo report of Pester is not used, but cannot be disabled.
$configuration.CodeCoverage.OutputPath = Join-Path ([System.IO.Path]::GetTempPath()) "pester-coverage.xml"
$result = Invoke-Pester -Configuration $configuration

# Convert coverage into SonarQube generic format, see
# https://docs.sonarsource.com/sonarqube-cloud/enriching/test-coverage/generic-test-data/
# A line is covered if any command on the line was executed.
$lines = @{}
foreach ($command in $result.CodeCoverage.CommandsMissed) {
  $lines["$($command.File)|$($command.Line)"] = $false
}
foreach ($command in $result.CodeCoverage.CommandsExecuted) {
  $lines["$($command.File)|$($command.Line)"] = $true
}

$coverage = New-Object System.Xml.XmlDocument
$root = $coverage.AppendChild($coverage.CreateElement("coverage"))
$root.SetAttribute("version", "1")
$lines.Keys |
  ForEach-Object {
    $file, $line = $_ -split '\|'
    [PSCustomObject]@{ File = $file; Line = [int]$line; Covered = $lines[$_] }
  } |
  Group-Object -Property File |
  ForEach-Object {
    $fileElement = $root.AppendChild($coverage.CreateElement("file"))
    # absolute path, because the base directory is determined by the SonarScanner for .NET
    $fileElement.SetAttribute("path", $_.Name)
    foreach ($line in ($_.Group | Sort-Object -Property Line)) {
      $lineElement = $fileElement.AppendChild($coverage.CreateElement("lineToCover"))
      $lineElement.SetAttribute("lineNumber", $line.Line)
      $lineElement.SetAttribute("covered", $line.Covered.ToString().ToLowerInvariant())
    }
  }
$coverageFilePath = Join-Path $repositoryRoot $coverageFile
$coverage.Save($coverageFilePath)
Write-Information "Coverage report written to $coverageFilePath" -InformationAction Continue

if ($result.Result -ne "Passed") {
  exit 1
}
