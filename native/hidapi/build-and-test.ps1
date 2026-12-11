# Existing tools only. No installation, publishing, DLL replacement or hardware access.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$OutputRoot,
    [Parameter(Mandatory=$true)][string]$MsvcRoot,
    [Parameter(Mandatory=$true)][string]$SdkIncludeRoot,
    [Parameter(Mandatory=$true)][string]$SdkLibRoot,
    [Parameter(Mandatory=$true)][string]$OfficialDll,
    [string]$SourceArchive,
    [string]$PythonExecutable = 'python'
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$sourceUrl = 'https://github.com/libusb/hidapi/archive/refs/tags/hidapi-0.15.0.zip'
$sourceSha = 'DEA0C29849E7CAC86A4561BF36BA0D97A755A16DC99B9E75714F4AF7EA2AF2F1'
$officialSha = 'D4C05BA2138CB5259A7F796464B5EAA63B9F8F67BB5CB003F96989244EE01583'
if (-not [IO.Path]::IsPathRooted($OutputRoot)) { throw 'OutputRoot must be absolute' }
$OutputRoot = [IO.Path]::GetFullPath($OutputRoot)
if ($OutputRoot -notmatch '^[A-Za-z]:\\.+') {
    throw 'OutputRoot must be a fresh directory below a local drive root (for example D:\... or C:\...)'
}
$parent = $OutputRoot
while ($parent) {
    if (Test-Path -LiteralPath $parent) {
        $item = Get-Item -LiteralPath $parent -Force
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "OutputRoot parent is a reparse point: $parent"
        }
    }
    $parent = [IO.Path]::GetDirectoryName($parent)
}
if (Test-Path -LiteralPath $OutputRoot) {
    if (@(Get-ChildItem -LiteralPath $OutputRoot -Force).Count) {
        throw 'OutputRoot must be empty; prior evidence is never overwritten or deleted'
    }
}
$MsvcRoot = (Resolve-Path -LiteralPath $MsvcRoot).Path
$SdkIncludeRoot = (Resolve-Path -LiteralPath $SdkIncludeRoot).Path
$SdkLibRoot = (Resolve-Path -LiteralPath $SdkLibRoot).Path
$OfficialDll = (Resolve-Path -LiteralPath $OfficialDll).Path
if ((Get-FileHash -LiteralPath $OfficialDll -Algorithm SHA256).Hash -ne $officialSha) {
    throw 'OfficialDll must be the pinned official x64 HIDAPI 0.15.0 DLL'
}
$compiler = Join-Path $MsvcRoot 'bin\Hostx64\x64\cl.exe'
$dumpbin = Join-Path $MsvcRoot 'bin\Hostx64\x64\dumpbin.exe'
foreach ($path in @($compiler, $dumpbin, (Join-Path $MsvcRoot 'include\vcruntime.h'),
        (Join-Path $MsvcRoot 'lib\x64\libcmt.lib'), (Join-Path $MsvcRoot 'lib\x64\libcmtd.lib'),
        (Join-Path $SdkIncludeRoot 'um\Windows.h'),
        (Join-Path $SdkIncludeRoot 'ucrt\stdio.h'), (Join-Path $SdkLibRoot 'um\x64\kernel32.lib'),
        (Join-Path $SdkLibRoot 'ucrt\x64\libucrt.lib'), (Join-Path $SdkLibRoot 'ucrt\x64\libucrtd.lib'))) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Existing tool input missing: $path" }
}
$python = (Get-Command $PythonExecutable -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
if ($SourceArchive) { $SourceArchive = (Resolve-Path -LiteralPath $SourceArchive).Path }
$verifier = Join-Path $PSScriptRoot 'prepare_and_verify.py'
$harness = Join-Path $PSScriptRoot 'lifetime_tests.c'
$threadHarness = Join-Path $PSScriptRoot 'thread_error_tests.c'
$dllThreadHarness = Join-Path $PSScriptRoot 'dll_thread_error_tests.c'
$patch = Join-Path $PSScriptRoot 'windows-lifetime.patch'
New-Item -ItemType Directory -Path $OutputRoot -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $OutputRoot 'temp'),(Join-Path $OutputRoot 'build'),(Join-Path $OutputRoot 'build\control') | Out-Null
$savedEnvironment = @{}
foreach ($name in @('PATH','INCLUDE','LIB','TMP','TEMP','CL','_CL_','PYTHONDONTWRITEBYTECODE')) {
    $savedEnvironment[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
}
Push-Location -LiteralPath $OutputRoot
try {
    $env:PATH = (Join-Path $MsvcRoot 'bin\Hostx64\x64') + ';' + $savedEnvironment['PATH']
    $env:INCLUDE = "$MsvcRoot\include;$SdkIncludeRoot\ucrt;$SdkIncludeRoot\shared;$SdkIncludeRoot\um;$SdkIncludeRoot\winrt"
    $env:LIB = "$MsvcRoot\lib\x64;$SdkLibRoot\um\x64;$SdkLibRoot\ucrt\x64"
    $env:TMP = Join-Path $OutputRoot 'temp'; $env:TEMP = $env:TMP
    $env:CL = ''; $env:_CL_ = ''; $env:PYTHONDONTWRITEBYTECODE = '1'
    $archive = Join-Path $OutputRoot 'hidapi-0.15.0-source.zip'
    if ($SourceArchive) { Copy-Item -LiteralPath $SourceArchive -Destination $archive }
    else { Invoke-WebRequest -Uri $sourceUrl -OutFile $archive }
    if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $sourceSha) {
        throw 'Source archive SHA-256 mismatch; source was not unpacked or compiled'
    }
    & $python $verifier prepare --output-root $OutputRoot --official-dll $OfficialDll --patch $patch
    if ($LASTEXITCODE -ne 0) { throw 'Pinned source/patch preparation failed' }
    $buildInputs = [ordered]@{
        compiler = $compiler; compiler_sha256 = (Get-FileHash -LiteralPath $compiler).Hash
        compiler_version = (Get-Item -LiteralPath $compiler).VersionInfo.FileVersion
        msvc_root = $MsvcRoot; sdk_include_root = $SdkIncludeRoot; sdk_lib_root = $SdkLibRoot
        official_dll = $OfficialDll; source_archive_sha256 = $sourceSha
        native_flags = '/std:c11 /O2 /MT /Zi /W3 /WX /D_WIN32_WINNT=0x0A00 /DHIDAPI_THREAD_ERROR_DLLMAIN /LD /DEBUG:FULL'
        harness_flags = '/std:c11 /O2 /MT /W4 /WX (negative-control variants /wd4505 only); thread-error harness /Od /MTd /D_DEBUG (CRT debug heap)'
        exit_hook_control_flags = 'native_flags without /DHIDAPI_THREAD_ERROR_DLLMAIN (negative control only, never deployed)'
        repository_directory = $PSScriptRoot
    }
    $buildInputs | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath 'build-inputs.json' -Encoding UTF8
    function Invoke-Logged([string]$Executable, [string[]]$Arguments, [string]$Log) {
        & $Executable @Arguments *> $Log
        return $LASTEXITCODE
    }
    $common = @('/nologo','/std:c11','/W4','/WX','/O2','/MT','/TC','/D_WIN32_WINNT=0x0A00',"/I$OutputRoot")
    $arguments = $common + @('/Fo:build\lifetime_tests.obj','/Fe:build\lifetime_tests.exe',
        '/Fd:build\lifetime_tests.pdb',$harness,'/link','/INCREMENTAL:NO')
    if ((Invoke-Logged $compiler $arguments 'build-tests.log') -ne 0) { throw 'Harness compile failed: build-tests.log' }
    $candidateExit = Invoke-Logged '.\build\lifetime_tests.exe' @() 'test-results.json'
    if ($candidateExit -ne 0) { throw 'Harness failed: test-results.json' }
    $arguments = $common + @('/wd4505','/DBASELINE_EXPECT_FAILURE','/DPRODUCTION_INCLUDE="upstream-lifetime.inc"',
        '/Fo:build\upstream_tests.obj','/Fe:build\upstream_tests.exe','/Fd:build\upstream_tests.pdb',
        $harness,'/link','/INCREMENTAL:NO')
    if ((Invoke-Logged $compiler $arguments 'build-upstream-tests.log') -ne 0) { throw 'Upstream write control compile failed' }
    $writeExit = Invoke-Logged '.\build\upstream_tests.exe' @() 'upstream-negative-control.log'
    if ($writeExit -ne 1) { throw "Expected original write ownership failure, received exit $writeExit" }
    $arguments = $common + @('/wd4505','/DBASELINE_CLOSE_EXPECT_FAILURE','/DPRODUCTION_INCLUDE="upstream-lifetime.inc"',
        '/Fo:build\upstream_close_tests.obj','/Fe:build\upstream_close_tests.exe','/Fd:build\upstream_close_tests.pdb',
        $harness,'/link','/INCREMENTAL:NO')
    if ((Invoke-Logged $compiler $arguments 'build-upstream-close-tests.log') -ne 0) { throw 'Upstream close control compile failed' }
    $closeExit = Invoke-Logged '.\build\upstream_close_tests.exe' @() 'upstream-close-negative-control.log'
    if ($closeExit -ne 1) { throw "Expected original close ownership failure, received exit $closeExit" }
    $debugHarness = @('/nologo','/std:c11','/W4','/WX','/Od','/MTd','/D_DEBUG','/TC','/D_WIN32_WINNT=0x0A00',"/I$OutputRoot")
    $arguments = $debugHarness + @('/Fo:build\thread_error_tests.obj','/Fe:build\thread_error_tests.exe',
        '/Fd:build\thread_error_tests.pdb',$threadHarness,'/link','/INCREMENTAL:NO')
    if ((Invoke-Logged $compiler $arguments 'build-thread-error-tests.log') -ne 0) { throw 'Thread-error harness compile failed' }
    $threadExit = Invoke-Logged '.\build\thread_error_tests.exe' @() 'thread-error-results.json'
    if ($threadExit -ne 0) { throw 'Thread-error harness failed: thread-error-results.json' }
    $arguments = $debugHarness + @('/wd4505','/DBASELINE_THREAD_EXPECT_FAILURE','/DPRODUCTION_INCLUDE="upstream-thread-error.inc"',
        '/Fo:build\upstream_thread_error_tests.obj','/Fe:build\upstream_thread_error_tests.exe',
        '/Fd:build\upstream_thread_error_tests.pdb',$threadHarness,'/link','/INCREMENTAL:NO')
    if ((Invoke-Logged $compiler $arguments 'build-upstream-thread-error-tests.log') -ne 0) { throw 'Upstream thread-error control compile failed' }
    $upstreamThreadExit = Invoke-Logged '.\build\upstream_thread_error_tests.exe' @() 'upstream-thread-error-negative-control.log'
    if ($upstreamThreadExit -ne 1) { throw "Expected original shared global error failure, received exit $upstreamThreadExit" }
    $dllArguments = @('/nologo','/std:c11','/W3','/WX','/O2','/TC','/D_WIN32_WINNT=0x0A00','/DWIN32','/D_WINDOWS',
        '/MT','/Zi','/Icandidate-source\hidapi','/Icandidate-source\windows','/LD')
    $arguments = $dllArguments + @('/DHIDAPI_THREAD_ERROR_DLLMAIN','/Fo:build\',
        '/Fe:build\hidapi.dll','/Fd:build\hidapi-compile.pdb','candidate-source\windows\hid.c','/link',
        '/INCREMENTAL:NO','/IMPLIB:build\hidapi.lib','/DEBUG:FULL','/PDB:build\hidapi.pdb','kernel32.lib')
    if ((Invoke-Logged $compiler $arguments 'build-dll.log') -ne 0) { throw 'Native DLL compile failed: build-dll.log' }
    # Negative control only: identical source/flags without the thread-exit hook. Never deployed.
    $arguments = $dllArguments + @('/Fo:build\control\','/Fe:build\control\hidapi-no-exit-hook.dll',
        '/Fd:build\control\hidapi-no-exit-hook-compile.pdb','candidate-source\windows\hid.c','/link',
        '/INCREMENTAL:NO','/IMPLIB:build\control\hidapi-no-exit-hook.lib','/DEBUG:FULL',
        '/PDB:build\control\hidapi-no-exit-hook.pdb','kernel32.lib')
    if ((Invoke-Logged $compiler $arguments 'build-control-dll.log') -ne 0) { throw 'Control DLL compile failed: build-control-dll.log' }
    $arguments = $common + @('/Fo:build\dll_thread_error_tests.obj','/Fe:build\dll_thread_error_tests.exe',
        '/Fd:build\dll_thread_error_tests.pdb',$dllThreadHarness,'/link','/INCREMENTAL:NO')
    if ((Invoke-Logged $compiler $arguments 'build-dll-thread-error-tests.log') -ne 0) { throw 'DLL thread-error harness compile failed' }
    $scratch = Join-Path $OutputRoot 'temp'
    $dllThreadExit = Invoke-Logged '.\build\dll_thread_error_tests.exe' @((Join-Path $OutputRoot 'build\hidapi.dll'), $scratch) 'dll-thread-error-results.json'
    if ($dllThreadExit -ne 0) { throw 'Candidate DLL thread-error test failed: dll-thread-error-results.json' }
    $noHookExit = Invoke-Logged '.\build\dll_thread_error_tests.exe' @((Join-Path $OutputRoot 'build\control\hidapi-no-exit-hook.dll'), $scratch) 'dll-without-exit-hook-control.log'
    if ($noHookExit -ne 1) { throw "Expected the DLL without the thread-exit hook to leak, received exit $noHookExit" }
    [ordered]@{candidate=$candidateExit; upstream_write=$writeExit; upstream_close=$closeExit; thread_error=$threadExit;
        upstream_thread_error=$upstreamThreadExit; dll_thread_error=$dllThreadExit; dll_without_exit_hook=$noHookExit} |
        ConvertTo-Json | Set-Content -LiteralPath 'test-exit-codes.json' -Encoding UTF8
    & $python $verifier verify --output-root $OutputRoot --official-dll $OfficialDll --dumpbin $dumpbin
    if ($LASTEXITCODE -ne 0) { throw 'Artifact/ABI verification failed' }
    Write-Output "PREPARED ONLY: $OutputRoot\preparation-receipt.json"
}
finally {
    Pop-Location
    foreach ($name in $savedEnvironment.Keys) {
        [Environment]::SetEnvironmentVariable($name, $savedEnvironment[$name], 'Process')
    }
}