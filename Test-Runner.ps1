# Run in PowerShell 7.3+ from the project root after the README publish step.
$ErrorActionPreference='Stop'
$lib=[Reflection.Assembly]::LoadFile((Resolve-Path .\bin\Release\net8.0-windows\win-x64\ElectronNetworkShareRunner.dll).Path).GetType("Program")
$retry=$lib.GetMethod('Retry',[Reflection.BindingFlags]'NonPublic,Static').MakeGenericMethod([int])
Add-Type 'public class TestRetry { public static int n=0; public static int Run(){if(++n<3)throw new System.IO.IOException();return 55;} }'
$action=[Func[int]][TestRetry]::Run
if($retry.Invoke($null,@($action)) -ne 55 -or [TestRetry]::n -ne 3){throw 'retry failed'}
'retry pass'
$testDir=[IO.Directory]::CreateTempSubdirectory("ensrcheck").FullName
$dir=Join-Path $testDir 'runtime'
$target=Join-Path $testDir 'test'
$link=Join-Path $dir 'test'
$j=Join-Path $testDir 'links.json'
$recover=$lib.GetMethod('Recover',[Reflection.BindingFlags]'NonPublic,Static')
[void][IO.Directory]::CreateDirectory($dir)
[void][IO.Directory]::CreateDirectory($target)
[void](New-Item -ItemType Junction -Path $link -Target $target)
[IO.File]::WriteAllText($j,(ConvertTo-Json -InputObject @($target)))
$recover.Invoke($null,@([string]$dir,[string]$j,$false))
if((Test-Path $link) -or (Test-Path $j) -or !(Test-Path $target)){throw 'cleanup failed'}
'recovery pass'
[void][IO.Directory]::CreateDirectory($link)
[IO.File]::WriteAllText($j,(ConvertTo-Json -InputObject @($target)))
try{$recover.Invoke($null,@([string]$dir,[string]$j,$false));throw 'not blocked'}catch{if($_.Exception.GetBaseException().Message -notlike '*保留现场*'){throw}}
if(!(Test-Path $link) -or !(Test-Path $j)){throw 'conflict failed'}
'conflict pass'
[IO.File]::Delete($j)
foreach($p in @($link,$target,$dir,$testDir)){[IO.Directory]::Delete($p)}
