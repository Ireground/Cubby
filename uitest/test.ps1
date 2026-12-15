$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms,System.Drawing,UIAutomationClient,UIAutomationTypes
Add-Type @"
using System;using System.Runtime.InteropServices;
public static class M{[DllImport("user32.dll")]public static extern bool SetCursorPos(int x,int y);[DllImport("user32.dll")]public static extern void mouse_event(uint f,int x,int y,uint d,IntPtr e);}
"@
$root=(Get-Location).Path; $shots="$root\shots"; New-Item -ItemType Directory -Force $shots|Out-Null
$data="$root\out\Data"; $st="$data\Storage"; New-Item -ItemType Directory -Force $st|Out-Null
$desk=[Environment]::GetFolderPath('DesktopDirectory')
$deny='C:\denied'; New-Item -ItemType Directory -Force $deny|Out-Null
icacls $deny /deny "$($env:USERNAME):(OI)(CI)(W,WD,AD)" | Out-Null
$ws=New-Object -ComObject WScript.Shell
$items=@()
$names='notepad','calc','mspaint','charmap','regedit','cmd','taskmgr','msinfo32','perfmon','write'
foreach($n in $names){$l=$ws.CreateShortcut("$st\$n.lnk");$l.TargetPath="C:\Windows\System32\$n.exe";$l.Save();$items+=@{Id=$n;Name=$n;Target="storage:$n.lnk";Moved=$true;OriginalPath="$deny\$n.lnk"}}
Set-Content "$st\realfile.txt" 'x'; $items+=@{Id='rf';Name='realfile';Target='storage:realfile.txt';Moved=$true;OriginalPath="$desk\realfile.txt"}
@{Categories=@(@{Id='a';Name='Audio';ColorHex='#3E8BFF';Items=$items},@{Id='b';Name='Video';ColorHex='#46A758';Items=@()})}|ConvertTo-Json -Depth 6|Set-Content "$data\layout.json"
@{Placement='Desktop';DesktopLeft=60;DesktopTop=40}|ConvertTo-Json|Set-Content "$data\settings.json"
(New-Object -ComObject Shell.Application).MinimizeAll(); Start-Sleep 1
Start-Process "$root\out\Cubby.exe"; Start-Sleep 5; Start-Process "$root\out\Cubby.exe"; Start-Sleep 2
$AE=[Windows.Automation.AutomationElement]
function Shot($n){$b=New-Object Drawing.Bitmap 720,740;$g=[Drawing.Graphics]::FromImage($b);$g.CopyFromScreen(0,0,0,0,$b.Size);$b.Save("$shots\$n.png")}
function Find($name,$last=$false){for($k=0;$k -lt 12;$k++){$c=New-Object Windows.Automation.PropertyCondition($AE::NameProperty,$name)
  foreach($w in $AE::RootElement.FindAll('Children',[Windows.Automation.Condition]::TrueCondition)){ $e=$w.FindAll('Descendants',$c); if($e.Count){ if($last){return $e[$e.Count-1]}; return $e[0]} };Start-Sleep -m 250}; Shot "missing"; throw "not found: $name"}
function Pt($name){$r=(Find $name).Current.BoundingRectangle; ,@([int]($r.X+$r.Width/2),[int]($r.Y+$r.Height/2))}
function Click($p,$right=$false,$n=1){[M]::SetCursorPos($p[0],$p[1])|Out-Null;Start-Sleep -m 200;for($i=0;$i -lt $n;$i++){if($right){[M]::mouse_event(8,0,0,0,0);[M]::mouse_event(16,0,0,0,0)}else{[M]::mouse_event(2,0,0,0,0);[M]::mouse_event(4,0,0,0,0)};Start-Sleep -m 60};Start-Sleep -m 700}
function Drag($a,$b){[M]::SetCursorPos($a[0],$a[1])|Out-Null;Start-Sleep -m 200;[M]::mouse_event(2,0,0,0,0);for($i=1;$i -le 9;$i++){[M]::SetCursorPos($a[0]+$i,$a[1]-$i)|Out-Null;Start-Sleep -m 30};for($i=1;$i -le 12;$i++){[M]::SetCursorPos([int]($a[0]+($b[0]-$a[0])*$i/12),[int]($a[1]+($b[1]-$a[1])*$i/12))|Out-Null;Start-Sleep -m 60};Start-Sleep -m 300;[M]::mouse_event(4,0,0,0,0);Start-Sleep 1}
function Keys($t){[Windows.Forms.SendKeys]::SendWait($t);Start-Sleep -m 700}
function Order{Start-Sleep 1;(((Get-Content "$data\layout.json" -Raw|ConvertFrom-Json).Categories[0].Items|%{if($_.IsSeparator){"[$($_.Name)]"}else{$_.Name}}) -join ' ')}
function Check($what,$ok){if($ok){"PASS  $what"}else{"FAIL  $what";$script:bad=1}}
$bad=0
Click (Pt 'Audio')
foreach($s in @(@('notepad','DAWs'),@('regedit','Plugins'),@('perfmon','Utils'))){Click (Pt $s[0]) $true;if($s[1] -eq 'DAWs'){Shot '1-menu'};Click (Pt ("Add separator above"+[char]0x2026));Keys $s[1];Keys '{ENTER}'}
Shot '2-separators'; $o=Order; $o
Check 'separators added' ($o -eq '[DAWs] notepad calc mspaint charmap [Plugins] regedit cmd taskmgr msinfo32 [Utils] perfmon write realfile')
Drag (Pt 'write') (Pt 'Plugins'); $o=Order;$o; Check 'icon dropped on separator goes first in section' ($o -like '*`[Plugins`] write regedit*')
Drag (Pt 'notepad') (Pt 'mspaint'); $o=Order;$o; Check 'reorder inside a section' ($o -like '*calc mspaint notepad charmap*')
Drag (Pt 'Utils') (Pt 'regedit'); $o=Order;$o; Check 'separator moves above icon' ($o -like '*write `[Utils`] regedit*')
$p=Pt 'perfmon'; $q=Pt 'realfile'; $gap=@(($q[0]+90),($q[1]-20)); Drag (Pt 'calc') $gap; $o=Order;$o; Check 'empty space drop at the end' ($o -like '*realfile calc')
$w=Pt 'write'; Drag (Pt 'cmd') @(($w[0]+160),($w[1]-20)); $o=Order;$o; Check 'empty space drop stays in that section' ($o -like '*write cmd `[Utils`]*')
$m=Pt 'mspaint'; $c=Pt 'charmap'; Drag (Pt 'taskmgr') @(($c[0]+5),($c[1]-30)); $o=Order;$o; Check 'icon from another section lands at icon' ($o -like '*notepad taskmgr charmap*')
Click (Pt 'DAWs') $false 2; Keys '^a'; Keys 'Studios'; Keys '{ENTER}'; $o=Order;$o; Check 'double-click rename' ($o -like '`[Studios`]*')
Click (Pt 'charmap') $true; Click (Pt 'Delete shortcut'); Start-Sleep 1; Shot '3-deleted'; $o=Order
Check 'delete shortcut: gone from Cubby' ($o -notlike '*charmap*'); Check 'gone from storage' (!(Test-Path "$st\charmap.lnk")); Check 'not on desktop' (!(Test-Path "$desk\charmap.lnk"))
$bin=(New-Object -ComObject Shell.Application).NameSpace(10).Items()|%{$_.Name}; Check "in Recycle Bin ($($bin -join ','))" (($bin -join ' ') -like '*charmap*')
Click (Pt 'cmd') $true; Click (Pt 'Put back on desktop'); Shot '4-putback'; $o=Order
Check 'put back when original place refuses: on own desktop' ((Test-Path "$desk\cmd.lnk") -and ($o -notlike '*cmd*'))
Click (Pt 'realfile') $true; Click (Pt ("Delete"+[char]0x2026)); Shot '5-realfile'; Keys '{ESC}'; Check 'real file asks first, Esc keeps it' (Test-Path "$st\realfile.txt")
Click (Pt 'Utils') $true; Click (Pt 'Remove separator'); $o=Order;$o; Check 'remove separator keeps icons' (($o -notlike '*Utils*') -and ($o -like '*regedit*'))
Get-Process Cubby|Stop-Process; $s=Get-Content "$data\settings.json" -Raw|ConvertFrom-Json; $s.OpenStyle='Accordion'; $s|ConvertTo-Json|Set-Content "$data\settings.json"; Start-Sleep 1
Start-Process "$root\out\Cubby.exe"; Start-Sleep 4; Start-Process "$root\out\Cubby.exe"; Start-Sleep 2; Click (Pt 'Audio'); Shot '6-accordion'
if(Test-Path "$data\error.log"){Get-Content "$data\error.log";$bad=1}
exit $bad
