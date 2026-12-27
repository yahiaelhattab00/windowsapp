$ErrorActionPreference='Continue'
try { Set-DisplayResolution -Width 1920 -Height 1080 -Force } catch { "$_" }
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
$out = Join-Path $PWD 'shots'; New-Item -ItemType Directory -Force $out | Out-Null
$data = 'C:\xrdemo'; New-Item -ItemType Directory -Force "$data\Images" | Out-Null
$prog = "$env:ProgramData\ElhattabXRay"; New-Item -ItemType Directory -Force $prog | Out-Null
# made-up patients and made-up pictures only
$rnd = New-Object Random 5
for ($k=0;$k -lt 6;$k++) {
  $b = New-Object Drawing.Bitmap 900,1200; $g=[Drawing.Graphics]::FromImage($b); $g.Clear([Drawing.Color]::FromArgb(25,25,25)); $g.SmoothingMode='AntiAlias'
  for ($t=0;$t -lt 3;$t++) { $c=150+$rnd.Next(80); $br=New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb($c,$c,$c)); $x=60+$t*280; $g.FillEllipse($br,$x,120,240,340); $g.FillPie($br,$x+20,200,90,850,0,360); $g.FillPie($br,$x+130,200,90,850,0,360) }
  $b.Save("$data\Images\demo$k.png"); $g.Dispose(); $b.Dispose()
}
$fn='Mona','Ahmed','Sara','Omar','Laila','Youssef','Nour','Karim','Hana','Tarek'; $ln='Adel','Samir','Fathy','Nabil','Kamal','Rashad','Zaki'
$pats=@(); $imgs=@()
for ($i=1;$i -le 320;$i++) {
  $id="p$i"; $pats += @{Id=$id;Code="$i";Name="$($fn[$i%10]) $($ln[$i%7]) Demo";Phone1="0100000$('{0:d4}' -f $i)";Phone2='';BirthDate='';AgeYears=20+$i%50;AgeOn='2026-01-01';Gender=$(if($i%2){'Male'}else{'Female'});Address='';Email='';Notes='';MedicalHistory='';Created='2026-01-01 10:00:00'}
  $n=$i%4; for ($j=0;$j -lt $n;$j++) { $d=(Get-Date).AddDays(-$i*2-$j*30).ToString('yyyy-MM-dd HH:mm:ss'); $imgs += @{Id="x$i-$j";PatientId=$id;File="Images\demo$(($i+$j)%6).png";Source='';Taken=$d;Teeth='16';SeriesId='';Slot=-1;Gamma=100;Note='';Marks=@();Style=3;TakenBy='Demo'} }
  if ($i -eq 3) { for ($j=1;$j -le 4;$j++) { $d=(Get-Date).AddDays(-6).AddMinutes(-$j).ToString('yyyy-MM-dd HH:mm:ss'); $imgs += @{Id="xx$j";PatientId=$id;File="Images\demo$j.png";Source='';Taken=$d;Teeth="$(16+$j*10)";SeriesId='';Slot=-1;Gamma=100;Note=$(if($j -eq 2){'Check again'}else{''});Marks=@();Style=3;TakenBy='Demo'} } }
}
$imgs += @{Id="in1";PatientId='';File="Images\demo1.png";Source='';Taken=(Get-Date).ToString('yyyy-MM-dd HH:mm:ss');Teeth='';SeriesId='';Slot=-1;Gamma=100;Note='';Marks=@();Style=3;TakenBy=''}
@{Patients=$pats;Images=$imgs;Series=@();NextCode=321} | ConvertTo-Json -Depth 6 -Compress | Set-Content "$data\xray-data.json" -Encoding UTF8
$v=([xml](Get-Content XRay\XRay.csproj)).Project.PropertyGroup.Version | ?{$_} | select -First 1
$sig='[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h,int n);[DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);[DllImport("user32.dll")] public static extern void mouse_event(uint f,uint x,uint y,uint d,int e);'
Add-Type -Namespace W -Name U -MemberDefinition $sig
function Shot($n) { $s=[Windows.Forms.Screen]::PrimaryScreen.Bounds; $b=New-Object Drawing.Bitmap $s.Width,$s.Height; $g=[Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(0,0,0,0,$b.Size); $b.Save("$out\$n.png"); $g.Dispose(); $b.Dispose() }
function Clock($w,$t) { @{Day=(Get-Date).AddHours(-4).ToString('yyyy-MM-dd');Worked=$w;Round=0;Taken=$t;Streak=4;LastDay='';Done=$false} | ConvertTo-Json -Compress | Set-Content "$prog\hataba-clock.json" -Encoding ASCII }
function Click($x,$y) { [W.U]::SetCursorPos($x,$y)|Out-Null; Start-Sleep -Milliseconds 200; [W.U]::mouse_event(2,0,0,0,0); [W.U]::mouse_event(4,0,0,0,0); Start-Sleep -Milliseconds 1800 }
function Keys($k) { [Windows.Forms.SendKeys]::SendWait($k); Start-Sleep -Milliseconds 1500 }
function Go($name,$theme,$worked,$taken,$extra=@{}) {
  Get-Process ElhattabXRay -EA SilentlyContinue | Stop-Process -Force; Start-Sleep 2
  Remove-Item "$prog\starting.txt","$prog\crashes.txt" -EA SilentlyContinue
  $set=@{DataDir=$data;ThemeMode=$theme;DarkTheme=($theme -eq 1);LastVersion="$v";AssistantOn=$true;DirectSensor=$true;KpClientDir="C:\fakekp";AutoFile=$true;SettingsUnlocked=$true;BackupDir="C:\xrbackup";BackupEvery=1;BackupLast=(Get-Date).AddDays(-9).ToString("yyyy-MM-dd HH:mm:ss")}
  foreach ($k in $extra.Keys) { $set[$k]=$extra[$k] }
  $set | ConvertTo-Json | Set-Content "$prog\settings.json" -Encoding UTF8
  Clock $worked $taken
  $p=Start-Process xrdist\ElhattabXRay.exe -PassThru; Start-Sleep 14
  $p.Refresh(); [W.U]::ShowWindow($p.MainWindowHandle,3)|Out-Null; [W.U]::SetForegroundWindow($p.MainWindowHandle)|Out-Null; Start-Sleep 1
  Shot "$name-1-home"
}




function HoverAt($x,$y) { [W.U]::SetCursorPos($x,$y)|Out-Null; Start-Sleep -Milliseconds 700 }
function RClick($x,$y) { [W.U]::SetCursorPos($x,$y)|Out-Null; Start-Sleep -Milliseconds 200; [W.U]::mouse_event(8,0,0,0,0); [W.U]::mouse_event(16,0,0,0,0); Start-Sleep -Milliseconds 1200 }
$t=@(1,1,0)
# ---- autoclave page (3.11.0), made-up cycle records
$fl='C:\FLASH\Autoclave'; New-Item -ItemType Directory -Force $fl | Out-Null
$ci=[Globalization.CultureInfo]::InvariantCulture; $r=New-Object Random 7
function F($v,$f) { $v.ToString($f,$ci) }
for ($n=1000;$n -lt 1700;$n++) {
  if ($r.Next(100) -lt 6) { continue }
  $day=(Get-Date '2026-06-01').AddDays([math]::Floor(($n-1000)/5)); $h=9+($n%5)*2; $st=$day.AddHours($h)
  $hot=($r.Next(2) -eq 0); $set=$(if($hot){'134 2.10'}else{'121 1.10'}); $sp=$(if($hot){6}else{20}); $tt=$(if($hot){134.0}else{121.0}); $pp=$(if($hot){2.05}else{1.08})
  $bd=($n%60 -eq 0); if ($bd) { $set='B&D Test'; $sp='3.5'; $tt=134.0; $pp=2.05 }
  $bad=($n -ge 1300 -and $n -lt 1340) -or $r.Next(100) -lt 2; $dry=($n -ge 1500 -and $n -lt 1560)
  $hs=$st.AddMinutes(17); $he=$hs.AddMinutes([double]("$sp")).AddSeconds(8); $ce=$he.AddMinutes(8)
  $x="Sterilization   `r`n         Records`r`n================`r`nDate:Y$($day.ToString('yy'))M$($day.ToString('MM'))D$($day.ToString('dd'))`r`nCycle: $('{0:d5}' -f $n)`r`nC.N.: $set`r`n-B-SP=${sp}mDP=5m`r`n----------------`r`nC.S.T.: $($st.ToString('HH:mm:ss'))`r`n"
  for ($k=1;$k -le 3;$k++) { $a=$st.AddMinutes($k*4-3).ToString('HH:mm:ss'); $b=$st.AddMinutes($k*4-1).ToString('HH:mm:ss'); $v=$(if($dry){-0.02*$r.Next(3)}else{-0.80-0.01*$r.Next(3)})
    $x+="  Vp${k}:  $a`r`n      $(if($k -eq 1){'0.00 045.0'}else{'0.30 108.0'})`r`n  Pp${k}:  $b`r`n     $(F $v '0.00') 060.0`r`n" }
  if ($bad) { $x+="Time :  $($hs.ToString('HH:mm:ss'))`r`n*Cycle Exit*E9**`r`n" }
  else { $lo=$tt+0.4+$r.NextDouble()*0.3; $hi=$lo+0.3; $x+="H.S.T.: $($hs.ToString('HH:mm:ss'))`r`n Max: $(F ($pp+0.05) '0.00') $(F $hi '000.0')`r`n Min: $(F $pp '0.00') $(F $lo '000.0')`r`n Ave: $(F ($pp+0.02) '0.00') $(F (($lo+$hi)/2) '000.0')`r`nH.E.T.: $($he.ToString('HH:mm:ss'))`r`n" }
  $x+="D.S.T.: $($he.ToString('HH:mm:ss'))`r`n      0.30 112.0`r`nC.E.T.: $($ce.ToString('HH:mm:ss'))`r`n----------------`r`nResult: $(if($bad){'Fault'}else{'Passed'})`r`nOperator:`r`n`r`n================`r`n    Thanks"
  [IO.File]::WriteAllText("$fl\$('{0:d5}' -f $n).TXT",$x,[Text.Encoding]::ASCII)
}
Go 'a' 0 4898 $t @{AutoclaveDir=$fl;BackupLast=(Get-Date).ToString('yyyy-MM-dd HH:mm:ss')}
Click 52 360; Start-Sleep 3; Shot 'a-2-overview'
Click 225 137; Start-Sleep 1; Shot 'a-3-cycles'
Click 500 194; Keys '1300-1330'; Start-Sleep 1; Click 500 330; Shot 'a-4-search'
Click 52 173; Start-Sleep 1; Shot 'a-5-home-again'
Get-Process ElhattabXRay -EA SilentlyContinue | Stop-Process -Force
try { Set-DisplayResolution -Width 1366 -Height 768 -Force } catch { "$_" }
Start-Sleep 3
Go 'b' 1 4898 $t @{AutoclaveDir=$fl;BackupLast=(Get-Date).ToString('yyyy-MM-dd HH:mm:ss')}
Click 52 356; Start-Sleep 3; Shot 'b-2-overview'
Click 225 137; Start-Sleep 1; Click 500 420; Shot 'b-3-cycles'
Get-Process ElhattabXRay -EA SilentlyContinue | Stop-Process -Force
Get-Content "$prog\log.txt" -Tail 120 | Set-Content "$out\log.txt"
if (Test-Path "$prog\crashes.txt") { Get-Content "$prog\crashes.txt" -Tail 80 | Add-Content "$out\log.txt" }
