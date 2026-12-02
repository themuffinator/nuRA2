# nuRA2 PowerShell build & validation entry point

param(
	[Parameter(Position = 0)]
	[string]$Command = "",

	[Parameter(Position = 1, ValueFromRemainingArguments = $true)]
	[string[]]$ExtraArgs = @()
)

$ErrorActionPreference = "Stop"
$rootDir = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $rootDir

$configuration = "Release"
if ($ExtraArgs -contains "CONFIGURATION=Debug" -or $ExtraArgs -contains "-Debug") {
	$configuration = "Debug"
}

function Get-DefaultRid {
	$osArch = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString().ToLowerInvariant()
	$archSuffix = if ($osArch -eq "arm64") { "arm64" } else { "x64" }
	if ([System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform([System.Runtime.InteropServices.OSPlatform]::OSX)) {
		return "osx-$archSuffix"
	}
	if ([System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform([System.Runtime.InteropServices.OSPlatform]::Linux)) {
		return "linux-$archSuffix"
	}
	return "win-$archSuffix"
}

$rid = Get-DefaultRid
$env:ENGINE_DIR = ".."
$utilityDll = Join-Path (Join-Path $rootDir "bin") "OpenRA.Utility.dll"

function Assert-Dotnet {
	if (-not (Get-Command "dotnet" -ErrorAction SilentlyContinue)) {
		Write-Host "The .NET 10 SDK is required to build nuRA2. Download from https://dotnet.microsoft.com/download" -ForegroundColor Red
		exit 1
	}
}

function Invoke-Build {
	Assert-Dotnet
	Write-Host "Building nuRA2 ($configuration, $rid)..." -ForegroundColor Cyan
	dotnet build nuRA2.slnx -c $configuration --nologo -p:TargetPlatform=$rid
	if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
	Write-Host "Build succeeded." -ForegroundColor Green
}

function Invoke-Clean {
	Assert-Dotnet
	Write-Host "Cleaning nuRA2 build outputs..." -ForegroundColor Cyan
	dotnet clean nuRA2.slnx --nologo
	Remove-Item -Recurse -Force -ErrorAction Ignore (Join-Path $rootDir "bin")
	Get-ChildItem -Directory $rootDir -Filter "OpenRA.*" | ForEach-Object {
		Remove-Item -Recurse -Force -ErrorAction Ignore (Join-Path $_.FullName "obj")
	}
	Write-Host "Clean complete." -ForegroundColor Green
}

function Invoke-Tests {
	Assert-Dotnet
	Write-Host "Running OpenRA unit tests..." -ForegroundColor Cyan
	dotnet build OpenRA.Test/OpenRA.Test.csproj -c Debug --nologo -p:TargetPlatform=$rid
	if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
	dotnet test bin/OpenRA.Test.dll --test-adapter-path:. --nologo
	if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

function Invoke-Check {
	Assert-Dotnet
	Write-Host "Running Debug build with analyzers (-warnaserror) and static interface checks..." -ForegroundColor Cyan
	dotnet build nuRA2.slnx -c Debug -warnaserror --nologo -p:TargetPlatform=$rid
	if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
	dotnet $utilityDll all --check-explicit-interfaces
	if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
	dotnet $utilityDll all --check-conditional-trait-interface-overrides
	if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

function Invoke-YamlCheck {
	Assert-Dotnet
	if (-not (Test-Path $utilityDll)) {
		Invoke-Build
	}
	Write-Host "Checking ra2-content MiniYAML..." -ForegroundColor Cyan
	dotnet $utilityDll ra2-content --check-yaml
	if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

	foreach ($modId in @("ra2", "yr")) {
		Write-Host "Checking $modId MiniYAML..." -ForegroundColor Cyan
		$prevPref = $ErrorActionPreference
		$ErrorActionPreference = "Continue"
		try {
			$out = dotnet $utilityDll $modId --check-yaml 2>&1
			$rc = $LASTEXITCODE
		} finally {
			$ErrorActionPreference = $prevPref
		}
		$errors = @($out | Where-Object { $_ -match "^Error:" })
		$warnings = @($out | Where-Object { $_ -match "^Warning:" })
		Write-Host ("{0} --check-yaml: {1} errors, {2} warnings" -f $modId, $errors.Count, $warnings.Count) -ForegroundColor Cyan
		if ($rc -ne 0 -or $errors.Count -gt 0) {
			if ($errors.Count -gt 0) {
				$errors | ForEach-Object { Write-Host $_ -ForegroundColor Red }
			} else {
				$out | ForEach-Object { Write-Host $_ -ForegroundColor Red }
			}
			exit 1
		}
	}
}

function Invoke-DocsCheck {
	Write-Host "Checking roadmap contract and documentation links..." -ForegroundColor Cyan
	python tools/tests/roadmap_index_contract.py
	if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
	python tools/tests/docs_link_integrity.py
	if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

function Invoke-Version {
	$version = if ($ExtraArgs.Count -gt 0) {
		$ExtraArgs[0]
	} elseif (Get-Command "git" -ErrorAction SilentlyContinue) {
		$tag = git describe --tags --exact-match 2>$null
		if ($tag) { $tag } else { "git-" + (git rev-parse --short HEAD) }
	} else {
		"0.1.0-dev"
	}
	Set-Content -Path (Join-Path $rootDir "VERSION") -Value $version -NoNewline
	Write-Host "Version set to $version" -ForegroundColor Green
}

if ([string]::IsNullOrWhiteSpace($Command)) {
	Write-Host "nuRA2 build commands:"
	Write-Host "  all, a          Build engine, tools, and OpenRA.Mods.RA2"
	Write-Host "  clean, c        Remove bin/ and obj/ directories"
	Write-Host "  tests, ut       Run .NET unit test suite (OpenRA.Test)"
	Write-Host "  check, ck       Debug build (-warnaserror) + explicit interface / conditional trait checks"
	Write-Host "  test, t         Run OpenRA.Utility ra2-content, ra2, and yr --check-yaml"
	Write-Host "  docs            Run roadmap contract and docs link integrity checks"
	Write-Host "  version, v      Update VERSION file"
	exit 0
}

switch ($Command.ToLowerInvariant()) {
	{ $_ -in "all", "a" } { Invoke-Build }
	{ $_ -in "clean", "c" } { Invoke-Clean }
	{ $_ -in "tests", "ut" } { Invoke-Tests }
	{ $_ -in "check", "ck" } { Invoke-Check }
	{ $_ -in "test", "t" } { Invoke-YamlCheck }
	"docs" { Invoke-DocsCheck }
	{ $_ -in "version", "v" } { Invoke-Version }
	default {
		Write-Host "Unknown command '$Command'. Run without arguments for command list." -ForegroundColor Red
		exit 1
	}
}
