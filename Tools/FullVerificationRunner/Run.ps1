param([string]$Name='Smoke',[switch]$LockUniforms,[switch]$Control,[string[]]$Cases=@('Lab'),[string[]]$Runs=@('A1','B1','A2'))
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot '../Resolve-BuildPath.ps1')
$g=Resolve-BuildGameRoot -Path $env:RIMWORLD_DIR -Required
$g=(Get-Item -LiteralPath $g).FullName
$modsRoot=(Get-Item -LiteralPath (Join-Path $g 'Mods')).FullName
$h=Resolve-BuildPath -Path $env:HARMONY_PATH -EnvVar 'HARMONY_PATH' -ParamName 'HarmonyPath' -Purpose 'Harmony DLL' -Kind Leaf
$u="$env:USERPROFILE\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios"
$o="$PWD\Artifacts\Verification-Full"
$r='Tools/FullVerificationRunner'
if($Name -notmatch '^[a-zA-Z0-9][a-zA-Z0-9_-]*$' -or ($Cases|Where-Object {$_ -notin 'Lab','Aux','North','Frost','Auto'}) -or ($Runs|Where-Object {$_ -notin 'A1','B1','A2','C1','C2'})){throw 'Invalid verification output or scenario'}
if(Test-Path -LiteralPath "$o\$Name"){throw 'Choose a fresh run name'}
if(Get-Process RimWorld,RimWorldWin64 -ErrorAction SilentlyContinue){throw 'Game already running'}
foreach($letter in 'A','B'){
 if(!($Runs -match "^$letter")){continue}
 if(!(Test-Path -LiteralPath "$o\pkg$letter")){
  $frozen=if($letter -eq 'A'){'Artifacts\Round1-06aa\A'}else{'Artifacts\Round5\B'}
  & Tools/Copy-RuntimePackage.ps1 -Destination "$o\pkg$letter" -AssemblyDirectory "$PWD\$frozen"
 }
}
dotnet build $r -c Release "-p:RimWorldDir=$g" "-p:HarmonyPath=$h"
if($LASTEXITCODE){throw 'build failed'}
if(!(Test-Path "$o\$Name")){$null=New-Item -ItemType Directory "$o\$Name"}
Copy-Item "$r\bin\Release\net10.0\FullVerify.dll" "$o\$Name\Runner.dll"
if($Runs -match '^C'){
 & Tools/Copy-RuntimePackage.ps1 -Destination "$o\$Name\pkgC" -AssemblyDirectory "$PWD\1.7\Assemblies"
}
foreach($case in $Cases){foreach($run in $Runs){
 $letter=$run[0]
 $save="$o\$Name\$case\$run"
 $tag=[guid]::NewGuid().ToString('N').Substring(0,9)
 $base="RimUnity.FullVerify.$tag"
 $mod=Join-Path $modsRoot "$base.$letter"
 $test=Join-Path $modsRoot "$base.Runner"
 $id="chezhou.$base.$letter".ToLowerInvariant()
 $tid="chezhou.$base.runner".ToLowerInvariant()
 $process=$null
 $null=New-Item -ItemType Directory "$save\Config","$save\Saves","$save\shots"
 $owned=@()
 try{
 foreach($dir in $mod,$test){$null=New-Item -ItemType Directory $dir;$owned+=$dir;$null=New-Item -ItemType Directory "$dir\About"}
 $null=New-Item -ItemType Directory "$test\Assemblies"
 Copy-Item "$r\bin\Release\net10.0\FullVerify.dll" "$test\Assemblies"
 $meta=[xml](Get-Content Tools/PerformanceLoop/About.xml -Raw)
 $meta.ModMetaData.packageId=$tid
 $meta.ModMetaData.name='FullVerify'
 $meta.Save("$test\About\About.xml")
 $src=if($letter -eq 'C'){"$o\$Name\pkgC"}else{"$o\pkg$letter"}
 Copy-Item "$src\1.7","$src\LoadFolders.xml" $mod -Recurse
 $meta=[xml](Get-Content "$src\About\About.xml" -Raw)
 $meta.ModMetaData.packageId=$id
 $meta.Save("$mod\About\About.xml")
 $hash=@{}
 $frozen=switch($letter){'A'{'Artifacts\Round1-06aa\A'} 'B'{'Artifacts\Round5\B'} 'C'{'1.7\Assemblies'}}
 foreach($a in 'RimUnity','RimUnity.Core','RimUnity.Spine'){
 $hash[$a]=(Get-FileHash "$frozen\$a.dll").Hash
 if((Get-FileHash "$mod\1.7\Assemblies\$a.dll").Hash -ne $hash[$a]){throw 'Hash mismatch'}
 }
 $hash|ConvertTo-Json|Set-Content "$save\expected.json"
 Get-ChildItem "$u\Config" -File -Filter '*.xml'|Copy-Item -Destination "$save\Config"
 $prefs=[xml](Get-Content "$save\Config\Prefs.xml" -Raw)
 foreach($kv in @{screenWidth='1280';screenHeight='720';devMode='True';fullscreen='False';volumeMaster='0';edgeScreenScroll='False';scaleRelativeToSystem='False';uiScale='1';runInBackground='True'}.GetEnumerator()){
 $n=$prefs.DocumentElement.SelectSingleNode($kv.Key)
 if(!$n){$n=$prefs.CreateElement($kv.Key);$null=$prefs.DocumentElement.AppendChild($n)}
 $n.InnerText=$kv.Value
 }
 $prefs.Save("$save\Config\Prefs.xml")
 $mods=[xml](Get-Content "$save\Config\ModsConfig.xml" -Raw)
 $active=$mods.ModsConfigData.activeMods
 $active.RemoveAll()
 $arguments=@(('-savedatafolder="'+$save+'"'),'-fullverify')
 if($letter -eq 'C'){$arguments+='-nativeLines'}
 if($Control){$arguments+='-caseControl'}
 if($LockUniforms){
  $arguments+='-lockUniforms'
  foreach($cache in 'ShaderCache','TextureCache','BundleCache'){
   $source="$o\Fixed\$case\$run\$cache"
   if(Test-Path -LiteralPath $source){Copy-Item -LiteralPath $source -Destination $save -Recurse}
  }
 }
 if($case -eq 'Aux'){
 $arguments+='-fullverifyAux'
 $null=New-Item -ItemType Directory "$test\Defs","$test\Shaders\FullVerify"
 Copy-Item "$r\Light.xml" "$test\Defs"
 Copy-Item "$r\Light.vert.glsl" "$test\Shaders\FullVerify"
 }
 if($case -in 'Lab','Aux'){
 $ids=@('brrainz.harmony','ludeon.rimworld')+@($mods.ModsConfigData.knownExpansions.li)
 $arguments+='-quicktest'
 }else{
 $j=Get-Content "$o\$case.json" -Raw|ConvertFrom-Json -AsHashtable
 Copy-Item -LiteralPath $j.source -Destination "$save\Saves\Autostart.rws"
 if((Get-FileHash "$save\Saves\Autostart.rws").Hash -ne $j.sha256){throw 'Save mismatch'}
 $ids=$j.mods|Where-Object {$j.installed[$_].Count -gt 0}
 }
 foreach($m in @($ids)+@($tid)){
 if($m -in 'chezhou.rimunity','chezhou.rimunity_steam'){continue}
 if($m -eq 'ludeon.rimworld'){$n=$mods.CreateElement('li');$n.InnerText=$id;$null=$active.AppendChild($n)}
 $n=$mods.CreateElement('li');$n.InnerText=$m;$null=$active.AppendChild($n)
 }
 $mods.Save("$save\Config\ModsConfig.xml")
 Copy-Item "$save\Config\ModsConfig.xml" "$save\requested.xml"
 if(Test-Path "$r\presets.json"){Copy-Item "$r\presets.json" $save}
 $start=Get-Date
 $process=Start-Process "$g\RimWorld.exe" -WorkingDirectory $g -ArgumentList $arguments -WindowStyle Normal -PassThru
 Write-Output "$start $case $run PID=$($process.Id)"
 if(!$process.WaitForExit(360000)){throw "timeout $save"}
 if($process.ExitCode -or !(Test-Path "$save\done")){throw "Failed $save"}
 }finally{
 if($process -and !$process.HasExited){$process.Kill();$process.WaitForExit()}
 foreach($dir in $owned){$a=Get-Item -LiteralPath $dir
 if($a.Parent.FullName -ne $modsRoot -or !$a.Name.StartsWith("$base.") -or $a.LinkType){throw 'Unexpected cleanup path'}
 Remove-Item -LiteralPath $a.FullName -Force -Recurse}
 if($process){Copy-Item "$u\Logs\Player.log" "$save\Player.log"}
 }
}}
