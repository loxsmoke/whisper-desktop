param(
    [string] $RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
)

$ErrorActionPreference = "Stop"

$workerRoot = Join-Path $RepoRoot "workers\faster-whisper-cli"
$requirementsPath = Join-Path $workerRoot "requirements.txt"
$venvRoot = Join-Path $RepoRoot ".venv"
$venvPython = Join-Path $venvRoot "Scripts\python.exe"
$stampPath = Join-Path $venvRoot ".whisper-worker-requirements.sha256"
$pytorchCudaIndexUrl = "https://download.pytorch.org/whl/cu128"

if (-not (Test-Path -LiteralPath $requirementsPath)) {
    throw "Worker requirements file was not found at $requirementsPath."
}

if ($env:WHISPER_DESKTOP_PYTHON) {
    Write-Host "WHISPER_DESKTOP_PYTHON is set; skipping workspace Python bootstrap."
    return
}

function Find-Python {
    $candidates = @(
        @("py", "-3"),
        @("python"),
        @("python3")
    )

    foreach ($candidate in $candidates) {
        $command = $candidate[0]
        $arguments = if ($candidate.Length -gt 1) {
            $candidate[1..($candidate.Length - 1)]
        } else {
            @()
        }

        try {
            $versionOutput = & $command @arguments -c "import sys; print(f'{sys.executable}|{sys.version_info.major}.{sys.version_info.minor}')" 2>$null
            if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($versionOutput)) {
                continue
            }

            $parts = $versionOutput.Trim().Split("|", 2)
            if ($parts.Length -ne 2) {
                continue
            }

            $version = [version] $parts[1]
            if ($version.Major -eq 3 -and $version.Minor -ge 10) {
                return @{
                    Command = $command
                    Arguments = $arguments
                    Executable = $parts[0]
                    Version = $parts[1]
                }
            }
        }
        catch {
            continue
        }
    }

    return $null
}

function Invoke-Python {
    param(
        [Parameter(Mandatory = $true)]
        [string] $Python,

        [Parameter(Mandatory = $true)]
        [string[]] $Arguments
    )

    & $Python @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Python command failed with exit code $LASTEXITCODE`: $Python $($Arguments -join ' ')"
    }
}

function Test-VenvPython {
    if (-not (Test-Path -LiteralPath $venvPython)) {
        return $false
    }

    & $venvPython -c "import sys; print(sys.executable)" >$null 2>$null
    return $LASTEXITCODE -eq 0
}

function Find-Cuda12BinDirectory {
    $roots = New-Object System.Collections.Generic.List[string]

    if ($env:CUDA_PATH) {
        $roots.Add($env:CUDA_PATH)
    }

    [Environment]::GetEnvironmentVariables().GetEnumerator() |
        Where-Object { $_.Key -like "CUDA_PATH_V12*" -and $_.Value } |
        ForEach-Object { $roots.Add([string] $_.Value) }

    if ($IsWindows -or [Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT) {
        foreach ($registryPath in @(
            "HKLM:\SOFTWARE\NVIDIA Corporation\GPU Computing Toolkit\CUDA",
            "HKLM:\SOFTWARE\WOW6432Node\NVIDIA Corporation\GPU Computing Toolkit\CUDA"
        )) {
            try {
                Get-ChildItem -LiteralPath $registryPath -ErrorAction Stop |
                    Where-Object { $_.PSChildName -like "v12.*" } |
                    ForEach-Object {
                        $installDir = (Get-ItemProperty -LiteralPath $_.PSPath -Name InstallDir -ErrorAction SilentlyContinue).InstallDir
                        if ($installDir) {
                            $roots.Add([string] $installDir)
                        }
                    }
            }
            catch {
                continue
            }
        }
    }

    foreach ($root in $roots | Select-Object -Unique) {
        $binDirectory = Join-Path $root "bin"
        if (Test-Path -LiteralPath (Join-Path $binDirectory "cublas64_12.dll")) {
            return $binDirectory
        }
    }

    return $null
}

function Test-PyTorchCuda {
    if (-not (Test-VenvPython)) {
        return $false
    }

    & $venvPython -c "import torch, torchaudio; raise SystemExit(0 if torch.cuda.is_available() else 1)" >$null 2>$null
    return $LASTEXITCODE -eq 0
}

function Get-Sha256Hash {
    param([Parameter(Mandatory = $true)][string]$Path)

    $stream = [System.IO.File]::OpenRead($Path)
    try {
        $sha256 = [System.Security.Cryptography.SHA256]::Create()
        try {
            $bytes = $sha256.ComputeHash($stream)
            return -join ($bytes | ForEach-Object { $_.ToString("x2") })
        }
        finally {
            $sha256.Dispose()
        }
    }
    finally {
        $stream.Dispose()
    }
}

$requirementsHash = Get-Sha256Hash -Path $requirementsPath
$existingHash = if (Test-Path -LiteralPath $stampPath) {
    (Get-Content -LiteralPath $stampPath -Raw).Trim()
} else {
    ""
}
$cudaBinDirectory = Find-Cuda12BinDirectory
$cudaTorchSatisfied = -not $cudaBinDirectory -or $env:SkipWhisperCudaTorchInstall -eq "true" -or (Test-PyTorchCuda)

if ((Test-VenvPython) -and $existingHash -eq $requirementsHash -and $cudaTorchSatisfied) {
    Write-Host "Python worker environment is up to date."
    return
}

if (-not (Test-VenvPython)) {
    $python = Find-Python
    if ($null -eq $python) {
        throw @"
Python 3.10 or newer was not found. Install Python from https://www.python.org/downloads/windows/
or set WHISPER_DESKTOP_PYTHON to an existing interpreter before running dotnet run.
"@
    }

    Write-Host "Creating Python worker environment with $($python.Executable) ($($python.Version))..."
    & $python.Command @($python.Arguments + @("-m", "venv", $venvRoot))
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to create Python virtual environment at $venvRoot."
    }
}

Write-Host "Installing Python worker dependencies from $requirementsPath..."
Invoke-Python -Python $venvPython -Arguments @("-m", "pip", "install", "--upgrade", "pip")
Invoke-Python -Python $venvPython -Arguments @("-m", "pip", "install", "-r", $requirementsPath)

if ($cudaBinDirectory -and $env:SkipWhisperCudaTorchInstall -ne "true") {
    if (Test-PyTorchCuda) {
        Write-Host "PyTorch CUDA support is available for speaker separation."
    }
    else {
        Write-Host "CUDA 12 runtime found at $cudaBinDirectory; installing CUDA-enabled PyTorch for speaker separation..."
        Invoke-Python -Python $venvPython -Arguments @(
            "-m", "pip", "install",
            "--force-reinstall",
            "--upgrade",
            "torch",
            "torchaudio",
            "--index-url",
            $pytorchCudaIndexUrl
        )
    }
}

Set-Content -LiteralPath $stampPath -Value $requirementsHash -Encoding ASCII
Write-Host "Python worker environment is ready at $venvRoot."
