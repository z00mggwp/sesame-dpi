# Opens the gate on a real Windows, uses it with a real browser, and kills it.
# This changes the proxy setting of Windows, so it is meant for a test machine.
$ErrorActionPreference = 'Stop'
if (-not $env:CI) { throw 'Only for a test machine (set CI=1 to run it anyway)' }
$exe = Resolve-Path "$PSScriptRoot\..\build\SesameDPI.exe"
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings'
function Read-Setting { $k = Get-ItemProperty $key; "$($k.ProxyEnable)|$($k.ProxyServer)|$($k.ProxyOverride)|$($k.AutoConfigURL)" }
function Test-That($what, $ok) { if ($ok) { "ok    $what" } else { "FAIL  $what"; $script:bad = $true } }
function Wait-For($what, [scriptblock]$ready) { foreach ($i in 1..40) { if (& $ready) { Test-That $what $true; return }; Start-Sleep -Milliseconds 500 }; Test-That "$what ($(Read-Setting))" $false }
$before = Read-Setting
"before: $before"

$p = Start-Process $exe '--tray' -PassThru
Wait-For 'the gate opens and Windows uses it' { (Get-ItemProperty $key).ProxyServer -eq '127.0.0.1:8881' }
$listening = Get-NetTCPConnection -LocalPort 8881 -State Listen
Test-That 'it only listens on this computer' (@($listening | Where-Object LocalAddress -ne '127.0.0.1').Count -eq 0)

$edge = @("${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
foreach ($site in 'https://example.com', 'https://www.wikipedia.org') {
    $file = New-TemporaryFile
    $browser = Start-Process $edge '--headless=new', '--disable-gpu', '--no-first-run', "--user-data-dir=$env:TEMP\edge-test", '--dump-dom', $site -RedirectStandardOutput $file -RedirectStandardError "$file.err" -PassThru
    if (-not $browser.WaitForExit(60000)) { $browser.Kill() }
    $text = Get-Content $file -Raw
    Test-That "Edge opens $site through it ($($text.Length) characters)" ($text -match 'Example Domain|Wikipedia')
}
curl.exe -s -o NUL -w "%{http_code} %{http_connect}" -x http://127.0.0.1:8881 https://github.com | Tee-Object -Variable code | Out-Null
Test-That "curl through HTTP: $code" ($code -eq '200 200')
$code = curl.exe -s -o NUL -w "%{http_code}" --socks5-hostname 127.0.0.1:8881 https://github.com
Test-That "curl through SOCKS5: $code" ($code -eq '200')

Start-Process $exe
Start-Sleep 3
Test-That 'a second start does not make a second program' (@(Get-CimInstance Win32_Process -Filter "Name='SesameDPI.exe'" | Where-Object CommandLine -notmatch '--guard').Count -eq 1)

Stop-Process -Id $p.Id -Force
$wanted = if ($before.StartsWith('|')) { "0$before" } else { $before }
Wait-For 'after it was killed, the setting of Windows is as before' { (Read-Setting) -eq $wanted }
Wait-For 'and nothing of it is left running' { -not (Get-Process SesameDPI -ErrorAction SilentlyContinue) }
if ($bad) { exit 1 }
