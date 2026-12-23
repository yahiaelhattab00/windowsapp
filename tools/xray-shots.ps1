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
function Go($name,$theme,$worked,$taken) {
  Get-Process ElhattabXRay -EA SilentlyContinue | Stop-Process -Force; Start-Sleep 2
  Remove-Item "$prog\starting.txt","$prog\crashes.txt" -EA SilentlyContinue
  @{DataDir=$data;ThemeMode=$theme;DarkTheme=($theme -eq 1);LastVersion="$v";AssistantOn=$true;DirectSensor=$true;KpClientDir="C:\fakekp";AutoFile=$true} | ConvertTo-Json | Set-Content "$prog\settings.json" -Encoding UTF8
  Clock $worked $taken
  $p=Start-Process xrdist\ElhattabXRay.exe -PassThru; Start-Sleep 14
  $p.Refresh(); [W.U]::ShowWindow($p.MainWindowHandle,3)|Out-Null; [W.U]::SetForegroundWindow($p.MainWindowHandle)|Out-Null; Start-Sleep 1
  Shot "$name-1-home"
}



function Drag($pts) { [W.U]::SetCursorPos($pts[0][0],$pts[0][1])|Out-Null; Start-Sleep -Milliseconds 200; [W.U]::mouse_event(2,0,0,0,0); foreach($q in $pts){ [W.U]::SetCursorPos($q[0],$q[1])|Out-Null; [W.U]::mouse_event(1,0,0,0,0); Start-Sleep -Milliseconds 60 }; [W.U]::mouse_event(4,0,0,0,0); Start-Sleep -Milliseconds 800 }
Go 'm' 0 4898
Keys '^k'
[Windows.Forms.Clipboard]::SetText([string]::Join('', ('01000000003'.ToCharArray() | %{ [char](0x660 + [int]"$_") }))); Keys '^v'; Start-Sleep 2
Shot 'm-2-search'
Click 300 390; Start-Sleep 2; Shot 'm-3-page'
[W.U]::SetCursorPos(588,336)|Out-Null; Start-Sleep -Milliseconds 300; 1..2|%{[W.U]::mouse_event(2,0,0,0,0);[W.U]::mouse_event(4,0,0,0,0);Start-Sleep -Milliseconds 80}; Start-Sleep 5; Shot 'm-4-viewer'
Keys '+q'; Drag @(@(1000,300),@(1060,360),@(1120,430),@(1180,480))
Keys 'y'; $w=@(); for($i=0;$i -lt 30;$i++){ $w+=,@((900+$i*12),[int](720+40*[Math]::Sin($i/3))) }; Drag $w
[W.U]::SetCursorPos(700,900)|Out-Null; Start-Sleep 1; Shot 'm-5-marks'
Keys 'r'; Start-Sleep 1; Shot 'm-6-turned'
Keys 'u'; Start-Sleep 4; Shot 'm-7-chairside'
Get-Process ElhattabXRay -EA SilentlyContinue | Stop-Process -Force
Get-Content "$prog\log.txt" -Tail 60 | Set-Content "$out\log.txt"
