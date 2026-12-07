#!/usr/bin/env pwsh
#Requires -Version 7.6
[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"

$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$generate = Join-Path $scriptRoot "Generate-ReleaseNotes.ps1"

function Invoke-TestGit {
  param([string] $RepoRoot, [string[]] $Arguments)
  Push-Location $RepoRoot
  try {
    $output = & git @Arguments
    if ($LASTEXITCODE -ne 0) { throw "git $($Arguments -join ' ') failed with exit code $LASTEXITCODE" }
    return @($output)
  }
  finally { Pop-Location }
}

function Add-Commit {
  param([string] $RepoRoot, [string] $Subject)
  $file = Join-Path $RepoRoot "sample.txt"
  Add-Content -LiteralPath $file -Value $Subject -Encoding ASCII
  Invoke-TestGit -RepoRoot $RepoRoot -Arguments @("add", ".") | Out-Null
  Invoke-TestGit -RepoRoot $RepoRoot -Arguments @("commit", "-q", "-m", $Subject) | Out-Null
}

function Assert-Contains {
  param([string] $Text, [string] $Expected, [string] $Message)
  if ($Text -notmatch [regex]::Escape($Expected)) { throw "$Message`nExpected: $Expected`nGot:`n$Text" }
}

function Assert-NotContains {
  param([string] $Text, [string] $Expected, [string] $Message)
  if ($Text -match [regex]::Escape($Expected)) { throw "$Message`nUnexpected: $Expected`nGot:`n$Text" }
}

$root = Join-Path ([System.IO.Path]::GetTempPath()) ("vrcft-release-notes-" + [System.Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $root | Out-Null
try {
  Invoke-TestGit -RepoRoot $root -Arguments @("init", "-q", ".") | Out-Null
  Invoke-TestGit -RepoRoot $root -Arguments @("config", "user.name", "VRCFaceTracking Tests") | Out-Null
  Invoke-TestGit -RepoRoot $root -Arguments @("config", "user.email", "vrcft-tests@example.invalid") | Out-Null
  Invoke-TestGit -RepoRoot $root -Arguments @("config", "core.hooksPath", "/dev/null") | Out-Null
  Add-Commit -RepoRoot $root -Subject "chore: scaffold (2026.9.1.0-AB12)"
  Invoke-TestGit -RepoRoot $root -Arguments @("tag", "v2026.9.1.0") | Out-Null
  Start-Sleep -Seconds 1
  Add-Commit -RepoRoot $root -Subject "feat(filter): eye gaze linearisation (2026.9.2.0-CD34)"
  Add-Commit -RepoRoot $root -Subject "fix: keepalive flap"
  Add-Commit -RepoRoot $root -Subject "ci: lint job [skip changelog]"
  Add-Commit -RepoRoot $root -Subject "loose subject without a type"
  Invoke-TestGit -RepoRoot $root -Arguments @("tag", "v2026.9.2.0-beta") | Out-Null

  $assetsDir = Join-Path $root "assets"
  New-Item -ItemType Directory -Path $assetsDir | Out-Null
  $zipHash = 'a' * 64
  $tarHash = 'b' * 64
  [System.IO.File]::WriteAllText((Join-Path $assetsDir "VRCFaceTracking-2026.9.2.0-beta-win-x64.integrity.tsv"),
    "$zipHash`t64`tVRCFaceTracking-2026.9.2.0-beta-win-x64.zip`n$('c' * 64)`t8`tVRCFaceTracking.exe`n")
  [System.IO.File]::WriteAllText((Join-Path $assetsDir "VRCFaceTracking-2026.9.2.0-beta-linux-x64.integrity.tsv"),
    "$tarHash`t128`tVRCFaceTracking-2026.9.2.0-beta-linux-x64.tar.gz`n")
  $setupHash = 'd' * 64
  [System.IO.File]::WriteAllText((Join-Path $assetsDir "VRCFaceTracking-Setup-2026.9.2.0-beta.integrity.tsv"),
    "$setupHash`t256`tVRCFaceTracking-Setup-2026.9.2.0-beta.exe`n")

  $templateDir = Join-Path $root ".github/release-template"
  New-Item -ItemType Directory -Path $templateDir -Force | Out-Null
  [System.IO.File]::WriteAllText((Join-Path $templateDir "install-windows.md"), "## Install on Windows`n`nRun {setup-name}, or download {zip-name} from this release.`n")
  [System.IO.File]::WriteAllText((Join-Path $templateDir "install-linux.md"), "## Install on Linux`n`nDownload {zip-name} from this release.`n")
  [System.IO.File]::WriteAllText((Join-Path $templateDir "install-macos.md"), "## Install on macOS`n`nDownload {zip-name} from this release.`n")
  $out = Join-Path $root "notes.md"

  $changelog = Join-Path $root "changelog.md"
  $changelogText = "# VRCFaceTracking v2026.9.2.0-beta`n`n## What's Changed`n`n### Features`n- feat(filter): eye gaze linearisation by @RealWhyKnot in abc1234`n`n**Full Changelog**: https://github.com/RealWhyKnot/VRCFaceTracking/compare/v2026.9.1.0...v2026.9.2.0-beta`n"
  [System.IO.File]::WriteAllText($changelog, $changelogText, (New-Object System.Text.UTF8Encoding($false)))

  $text = (& $generate -Tag "v2026.9.2.0-beta" -RepoRoot $root -ChangelogPath $changelog -AssetsDir $assetsDir -OutFile $out) -join "`n"
  if ($LASTEXITCODE -ne 0) { throw "generator failed" }

  Assert-Contains -Text $text -Expected "# VRCFaceTracking v2026.9.2.0-beta" -Message "The changelog heading must survive."
  Assert-Contains -Text $text -Expected "- feat(filter): eye gaze linearisation by @RealWhyKnot in abc1234" -Message "The changelog body must survive."
  Assert-Contains -Text $text -Expected "compare/v2026.9.1.0...v2026.9.2.0-beta" -Message "Full changelog link missing."
  if ($text.IndexOf("# VRCFaceTracking v2026.9.2.0-beta") -ne 0) { throw "The changelog must lead the body." }
  Assert-Contains -Text $text -Expected "| Asset | Size (MiB) | SHA-256 |" -Message "Integrity table header missing."
  Assert-Contains -Text $text -Expected "| ``VRCFaceTracking-2026.9.2.0-beta-win-x64.zip`` | 0.00 | ``$zipHash`` |" -Message "Zip table row missing."
  Assert-Contains -Text $text -Expected "| ``VRCFaceTracking-2026.9.2.0-beta-linux-x64.tar.gz`` | 0.00 | ``$tarHash`` |" -Message "Tar table row missing."
  Assert-NotContains -Text $text -Expected "VRCFaceTracking-2026.9.2.0-beta-win-x64.integrity.tsv`` |" -Message "The integrity tsv must not get a table row."
  Assert-NotContains -Text $text -Expected "VRCFaceTracking.exe`` |" -Message "Per-file rows must not reach the table."
  Assert-Contains -Text $text -Expected ".integrity.tsv" -Message "Integrity companion note missing."
  Assert-Contains -Text $text -Expected "## Install on Windows" -Message "Windows install section missing."
  Assert-Contains -Text $text -Expected "Run ``VRCFaceTracking-Setup-2026.9.2.0-beta.exe``, or download ``VRCFaceTracking-2026.9.2.0-beta-win-x64.zip`` from this release." -Message "Windows setup and zip names not substituted."
  Assert-Contains -Text $text -Expected "| ``VRCFaceTracking-Setup-2026.9.2.0-beta.exe`` | 0.00 | ``$setupHash`` |" -Message "Setup table row missing."
  Assert-Contains -Text $text -Expected "Download ``VRCFaceTracking-2026.9.2.0-beta-linux-x64.tar.gz`` from this release." -Message "Linux archive name not substituted."
  Assert-NotContains -Text $text -Expected "## Install on macOS" -Message "macOS section must be skipped when no osx asset exists."
  if (-not (Test-Path -LiteralPath $out)) { throw "OutFile not written." }

  Remove-Item -LiteralPath (Join-Path $assetsDir "VRCFaceTracking-Setup-2026.9.2.0-beta.integrity.tsv")
  $threw = $false
  try { & $generate -Tag "v2026.9.2.0-beta" -RepoRoot $root -ChangelogPath $changelog -AssetsDir $assetsDir | Out-Null } catch { $threw = $true }
  if (-not $threw) { throw "A Windows section naming {setup-name} must throw when the release has no setup asset." }

  $missing = Join-Path $root "nope.md"
  $threw = $false
  try { & $generate -Tag "v2026.9.2.0-beta" -RepoRoot $root -ChangelogPath $missing | Out-Null } catch { $threw = $true }
  if (-not $threw) { throw "A missing changelog must throw." }

  $unicode = Join-Path $root "unicode.md"
  [System.IO.File]::WriteAllText($unicode, ("## What's Changed`n`n- feat: caf" + [char]0x00E9 + " by @RealWhyKnot in abc1234`n"), (New-Object System.Text.UTF8Encoding($false)))
  $threw = $false
  try { & $generate -Tag "v2026.9.2.0-beta" -RepoRoot $root -ChangelogPath $unicode | Out-Null } catch { $threw = $true }
  if (-not $threw) { throw "Non-ASCII in the changelog must throw." }

  Write-Host "Release notes tests passed."
}
finally {
  if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
}
