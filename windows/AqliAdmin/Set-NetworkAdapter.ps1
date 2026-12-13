[CmdletBinding()]
param(
  [Parameter(Mandatory = $true)]
  [ValidateRange(1, 2147483647)]
  [int]$InterfaceIndex,
  [Parameter(Mandatory = $true)]
  [ValidateSet('Dhcp', 'Static')]
  [string]$Mode,
  [Parameter(Mandatory = $true)]
  [string]$ResultFile,
  [string]$IPv4Address,
  [string]$SubnetMask,
  [int]$PrefixLength,
  [string]$Gateway,
  [string]$DnsServers
)

$ErrorActionPreference = 'Stop'

function Test-IPv4([string]$Value) {
  $parsed = $null
  return [Net.IPAddress]::TryParse($Value, [ref]$parsed) -and
    $parsed.AddressFamily -eq [Net.Sockets.AddressFamily]::InterNetwork -and
    $parsed.ToString() -eq $Value
}

function Test-UnicastIPv4([Net.IPAddress]$Address) {
  $firstOctet = $Address.GetAddressBytes()[0]
  return $firstOctet -gt 0 -and $firstOctet -lt 224 -and
    -not $Address.ToString().StartsWith('127.') -and
    -not $Address.ToString().StartsWith('169.254.')
}

function ConvertTo-IPv4Number([Net.IPAddress]$Address) {
  $bytes = $Address.GetAddressBytes()
  return [long]$bytes[0] * 16777216 + [long]$bytes[1] * 65536 +
    [long]$bytes[2] * 256 + [long]$bytes[3]
}

function Invoke-Netsh([string[]]$Arguments) {
  # نحتفظ بنص netsh لأنه يشرح سبب الفشل (مثل بطاقة غير موجودة أو إعداد مرفوض)
  $output = (& $script:netsh @Arguments 2>&1 | Out-String).Trim()
  if ($LASTEXITCODE -ne 0) {
    throw "رفض Windows تغيير إعداد البطاقة (netsh $LASTEXITCODE): $output"
  }
}

try {
  $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
  $principal = New-Object Security.Principal.WindowsPrincipal($identity)
  if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'تغيير إعداد بطاقة الشبكة يحتاج موافقة مسؤول Windows.'
  }

  $adapter = Get-NetAdapter -InterfaceIndex $InterfaceIndex -ErrorAction Stop
  $script:netsh = Join-Path $env:SystemRoot 'System32\netsh.exe'
  if (-not (Test-Path -LiteralPath $script:netsh -PathType Leaf)) {
    throw 'Windows netsh.exe was not found.'
  }

  if ($Mode -eq 'Dhcp') {
    # نستخدم أوامر NetTCPIP بدل netsh: netsh يفشل إذا كان DHCP مفعّلاً أصلاً على العنوان،
    # ويترك البوابة الثابتة القديمة أحياناً
    $ipInterface = Get-NetIPInterface -InterfaceIndex $InterfaceIndex -AddressFamily IPv4 -ErrorAction Stop
    if ($ipInterface.Dhcp -ne 'Enabled') {
      Get-NetIPAddress -InterfaceIndex $InterfaceIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue |
        Where-Object { $_.PrefixOrigin -eq 'Manual' } |
        Remove-NetIPAddress -Confirm:$false -ErrorAction Stop
      Get-NetRoute -InterfaceIndex $InterfaceIndex -DestinationPrefix '0.0.0.0/0' -ErrorAction SilentlyContinue |
        Remove-NetRoute -Confirm:$false -ErrorAction Stop
      Set-NetIPInterface -InterfaceIndex $InterfaceIndex -AddressFamily IPv4 -Dhcp Enabled -ErrorAction Stop
    }
    Set-DnsClientServerAddress -InterfaceIndex $InterfaceIndex -ResetServerAddresses -ErrorAction Stop
    if ($adapter.Status -ne 'Up') {
      [IO.File]::WriteAllText($ResultFile, 'OK: فُعّل DHCP، والبطاقة غير متصلة الآن؛ ستأخذ عنواناً عند اتصالها.', (New-Object Text.UTF8Encoding($false)))
      exit 0
    }
  } else {
    if (-not (Test-IPv4 $IPv4Address) -or -not (Test-IPv4 $SubnetMask) -or
        -not (Test-IPv4 $Gateway) -or $PrefixLength -lt 1 -or $PrefixLength -gt 30) {
      throw 'Static IPv4, subnet mask, gateway, or prefix length is invalid.'
    }
    if (-not (Test-UnicastIPv4 ([Net.IPAddress]::Parse($IPv4Address))) -or
        -not (Test-UnicastIPv4 ([Net.IPAddress]::Parse($Gateway)))) {
      throw 'Static IP and gateway must be unicast IPv4 addresses.'
    }

    $maskPrefix = 0
    $sawZero = $false
    foreach ($octet in ([Net.IPAddress]::Parse($SubnetMask).GetAddressBytes())) {
      for ($bit = 7; $bit -ge 0; $bit--) {
        $set = ($octet -band (1 -shl $bit)) -ne 0
        if ($set -and $sawZero) { throw 'Subnet mask bits must be contiguous.' }
        if ($set) { $maskPrefix++ } else { $sawZero = $true }
      }
    }
    if ($maskPrefix -ne $PrefixLength) { throw 'Subnet mask and prefix length do not match.' }

    $addressNumber = ConvertTo-IPv4Number ([Net.IPAddress]::Parse($IPv4Address))
    $maskNumber = ConvertTo-IPv4Number ([Net.IPAddress]::Parse($SubnetMask))
    $gatewayNumber = ConvertTo-IPv4Number ([Net.IPAddress]::Parse($Gateway))
    $networkNumber = $addressNumber -band $maskNumber
    $broadcastNumber = $networkNumber -bor (4294967295 -bxor $maskNumber)
    if ($addressNumber -eq $networkNumber -or $addressNumber -eq $broadcastNumber -or
        $gatewayNumber -eq $networkNumber -or $gatewayNumber -eq $broadcastNumber -or
        $addressNumber -eq $gatewayNumber -or
        ($gatewayNumber -band $maskNumber) -ne $networkNumber) {
      throw 'Static IP and gateway must be different host addresses in the same subnet.'
    }

    $dnsList = @($DnsServers -split '[,; ]+' | Where-Object { $_ })
    if ($dnsList.Count -eq 0) { throw 'At least one DNS server is required.' }
    foreach ($dns in $dnsList) {
      if (-not (Test-IPv4 $dns) -or
          -not (Test-UnicastIPv4 ([Net.IPAddress]::Parse($dns)))) {
        throw 'A DNS server is not a valid unicast IPv4 address.'
      }
    }

    Invoke-Netsh @(
      'interface', 'ipv4', 'set', 'address', ("name=" + $adapter.Name), 'source=static',
      ("address=" + $IPv4Address), ("mask=" + $SubnetMask), ("gateway=" + $Gateway),
      'gwmetric=1', 'store=persistent'
    )
    Invoke-Netsh @(
      'interface', 'ipv4', 'set', 'dnsservers', ("name=" + $adapter.Name), 'source=static',
      ("address=" + $dnsList[0]), 'register=primary', 'validate=no'
    )
    for ($i = 1; $i -lt $dnsList.Count; $i++) {
      Invoke-Netsh @(
        'interface', 'ipv4', 'add', 'dnsservers', ("name=" + $adapter.Name),
        ("address=" + $dnsList[$i]), ("index=" + ($i + 1)), 'validate=no'
      )
    }
  }

  [IO.File]::WriteAllText($ResultFile, 'OK', (New-Object Text.UTF8Encoding($false)))
  exit 0
} catch {
  [IO.File]::WriteAllText($ResultFile, $_.Exception.Message, (New-Object Text.UTF8Encoding($false)))
  exit 1
}
