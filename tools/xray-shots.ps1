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
Add-Content "$env:windir\System32\drivers\etc\hosts" "`n127.0.0.1 app.elhattab.online`n127.0.0.1 elhattab.online"
Add-Type -AssemblyName System.Security
$tok=[Convert]::ToBase64String([Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes('made-up'),[Text.Encoding]::UTF8.GetBytes('ElhattabXRay|clinic'),'LocalMachine'))
$d=(Get-Date).ToString('yyyy-MM-dd')
@{Today=@(@{id='A1';d=$d;t='10:00';n='Omar Nabil Demo';p='';x='p3';op='Filling';s='Scheduled'},@{id='A2';d=$d;t='11:30';n='Laila Kamal Demo';p='';x='p4';op='Endo';s='Scheduled'})} | ConvertTo-Json -Depth 5 | Set-Content "$prog\clinic-sync.json" -Encoding UTF8
@(@{PatientId='p3';PatientName='Omar Nabil Demo';Start=(Get-Date).AddMinutes(-36).ToString('yyyy-MM-dd HH:mm:ss');End='';FirstXray='';LastXray='';Xrays=0;Auto=$false;PausedAt='';PausedSeconds=0;Laps=@()}) | ForEach-Object { '[' + ($_ | ConvertTo-Json -Compress) + ']' } | Set-Content "$prog\cases.json" -Encoding UTF8
Go 's' 0 0 $t @{ClinicToken=$tok}
Keys '^f'; Keys 'Omar Nabil'; Start-Sleep 2; Shot 's-2-search'; Keys '{ENTER}'; Start-Sleep 5; Shot 's-3-patient'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$ae=[Windows.Automation.AutomationElement]
function Find($n) { $c=New-Object Windows.Automation.PropertyCondition($ae::NameProperty,$n); $e=$ae::RootElement.FindFirst('Descendants',$c); if($e){$r=$e.Current.BoundingRectangle; ,@([int]($r.X+$r.Width/2),[int]($r.Y+$r.Height/2))}else{"not found: $n"|Out-Host} }
$c=Find 'Status'; if($c){ Click $c[0] $c[1]; Shot 's-4-menu'; $d=Find 'Done'; if($d){ Click $d[0] $d[1]; Start-Sleep 2; Shot 's-5-done'; Click $c[0] $c[1]; Shot 's-6-menu-after' } }
Get-Content "$prog\cases.json","$prog\clinic-sync.json" | Set-Content "$out\state.txt"
Get-Process ElhattabXRay -EA SilentlyContinue | Stop-Process -Force
Get-Content "$prog\log.txt" -Tail 120 | Set-Content "$out\log.txt"
if (Test-Path "$prog\crashes.txt") { Get-Content "$prog\crashes.txt" -Tail 80 | Add-Content "$out\log.txt" }

