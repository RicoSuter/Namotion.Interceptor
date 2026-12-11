<#
.SYNOPSIS
Records the read-only UniFi Network API responses used by the tests and anonymizes them.

.DESCRIPTION
Usage: pwsh Record.ps1 -KeyPath <file containing an API key, preferably a read-only one> [-Console 192.168.1.1]

Only GET requests are sent. The Wi-Fi detail endpoint (wifi/broadcasts/{id}) is never called because it returns passphrases.
Before anything else every radiusConfiguration object is removed and every passphrase and presharedKeys entry is replaced with a placeholder (defense in depth).
Anonymization is consistent across files:
- MAC addresses become 00:00:5E:00:53:xx (02:00:5E:00:53:xx when the original is locally administered)
- private IPv4 addresses move into 10.0.0.0/8, one /16 per original /16, keeping the last two octets; any other IPv4 address, such as the public WAN address, becomes 203.0.113.x
- names become Client 01, Switch 01, Access Point 01, Gateway 01, Network 01, Wifi 01, Zone 01
- ids (and the site id) are replaced with new GUIDs
IPv6 addresses are not anonymized, so a response that contains one fails the recording before any file is written.
The raw responses are held in memory only, unless -RawCacheDirectory is given. fixture-index.json maps roles to anonymized ids.
The internal API responses stat-device.json and stat-sta.json are written by hand and never recorded, because stat/device carries device secrets; after a recording, align their MAC addresses with the new devices.json and clients.json.
#>
param(
    [Parameter(Mandatory)] [string] $KeyPath,
    [string] $Console = '192.168.1.1',
    # Optional. Raw responses are cached here (outside the repository) and replayed on later runs, so anonymization can be debugged without the console. They contain secrets: delete the directory afterwards.
    [string] $RawCacheDirectory
)
$ErrorActionPreference = 'Stop'
$outputDirectory = $PSScriptRoot
$apiKey = (Get-Content -Raw $KeyPath).Trim()
$baseUrl = "https://$Console/proxy/network/integration"

function Get-Api([string] $path) {
    if ($RawCacheDirectory) {
        New-Item -ItemType Directory -Force $RawCacheDirectory | Out-Null
        $cacheFile = Join-Path $RawCacheDirectory (($path -replace '[^A-Za-z0-9]', '_') + '.json')
        if (-not (Test-Path $cacheFile)) {
            $response = Invoke-WebRequest -Method Get -Uri "$baseUrl$path" -Headers @{ 'X-API-Key' = $apiKey } -SkipCertificateCheck
            Set-Content -Path $cacheFile -Value $response.Content -Encoding utf8
        }
        $content = Get-Content -Raw $cacheFile
    }
    else {
        $content = (Invoke-WebRequest -Method Get -Uri "$baseUrl$path" -Headers @{ 'X-API-Key' = $apiKey } -SkipCertificateCheck).Content
    }

    $node = $content | ConvertFrom-Json -AsHashtable -Depth 100
    if (Test-Ipv6 $node) {
        throw "The response of '$path' contains an IPv6 address. Anonymization covers IPv4 addresses only, so no fixture was written."
    }
    $node
}

# Whether a string anywhere in the node, a key or a value, contains an IPv6 address, alone or within text such as a CIDR.
function Test-Ipv6($node) {
    if ($node -is [System.Collections.IDictionary]) {
        foreach ($key in $node.Keys) {
            if ((Test-Ipv6 ([string]$key)) -or (Test-Ipv6 $node[$key])) { return $true }
        }
        return $false
    }
    if ($node -is [System.Collections.IList]) {
        foreach ($item in $node) { if (Test-Ipv6 $item) { return $true } }
        return $false
    }
    if ($node -is [string] -and $node.Contains(':')) {
        foreach ($token in $node -split '[\s,;/\[\]()"]+') {
            $address = $null
            if ($token.Contains(':') -and [System.Net.IPAddress]::TryParse($token, [ref] $address) -and $address.AddressFamily -eq [System.Net.Sockets.AddressFamily]::InterNetworkV6) {
                return $true
            }
        }
    }
    return $false
}

function Get-AllPages([string] $path) {
    $items = @()
    do {
        $page = Get-Api "${path}?limit=200&offset=$($items.Count)"
        $items += @($page.data)
    } while ($items.Count -lt $page.totalCount -and $page.count -gt 0)
    return $items
}

# Anonymization state
$guidMap = @{}; $macMap = @{}; $ipMap = @{}; $prefixMap = @{}; $nameMap = @{}; $labelCounters = @{}; $hexMap = @{}
function Get-Guid([string] $value) {
    $key = $value.ToLowerInvariant()
    if (-not $guidMap.ContainsKey($key)) { $guidMap[$key] = [guid]::NewGuid().ToString() }
    $guidMap[$key]
}
function Get-Mac([string] $value) {
    $key = $value.ToLowerInvariant()
    if (-not $macMap.ContainsKey($key)) {
        $locallyAdministered = ([Convert]::ToInt32($key.Substring(0, 2), 16) -band 2) -ne 0
        $first = if ($locallyAdministered) { '02' } else { '00' }
        $macMap[$key] = '{0}:00:5E:00:53:{1:X2}' -f $first, ($macMap.Count + 1)
    }
    $macMap[$key]
}
function Get-Ip([string] $value) {
    if ($value -in '0.0.0.0', '255.255.255.255') { return $value }
    if (-not $ipMap.ContainsKey($value)) {
        $octets = $value.Split('.')
        $isPrivate = $octets[0] -eq '10' -or ($octets[0] -eq '192' -and $octets[1] -eq '168') -or ($octets[0] -eq '172' -and [int]$octets[1] -ge 16 -and [int]$octets[1] -le 31)
        if ($isPrivate) {
            $prefix = "$($octets[0]).$($octets[1])"
            if (-not $prefixMap.ContainsKey($prefix)) { $prefixMap[$prefix] = $prefixMap.Count }
            $ipMap[$value] = "10.$($prefixMap[$prefix]).$($octets[2]).$($octets[3])"
        }
        else {
            $publicCount = @($ipMap.Values | Where-Object { $_ -like '203.0.113.*' }).Count
            $ipMap[$value] = "203.0.113.$($publicCount + 1)"
        }
    }
    $ipMap[$value]
}
function Get-Hex([string] $value) {
    if (-not $hexMap.ContainsKey($value)) { $hexMap[$value] = '{0:x16}' -f ($hexMap.Count + 1) }
    $hexMap[$value]
}
function Get-Label([string] $prefix) {
    $labelCounters[$prefix] = 1 + [int]$labelCounters[$prefix]
    '{0} {1:D2}' -f $prefix, $labelCounters[$prefix]
}
function Get-DevicePrefix($device) {
    if ($device.model -match '^(UCG|UDM|UDR|UXG|UDW|UCK)') { return 'Gateway' }
    if ($device.features -contains 'accessPoint') { return 'Access Point' }
    return 'Switch'
}

# Removes secrets from the raw response before anything else touches it.
function Remove-Secrets($node) {
    if ($node -is [System.Collections.IDictionary]) {
        $node.Remove('radiusConfiguration')
        foreach ($key in @($node.Keys)) {
            if ($key -eq 'passphrase' -and $node[$key] -is [string]) { $node[$key] = 'PLACEHOLDER' }
            elseif ($key -eq 'presharedKeys') { $node[$key] = @() }
            else { Remove-Secrets $node[$key] }
        }
    }
    elseif ($node -is [System.Collections.IList]) {
        foreach ($item in $node) { Remove-Secrets $item }
    }
}

function Convert-Name($object, [string] $kind) {
    $key = if ($object.ContainsKey('id')) { "${kind}:$($object['id'])" } else { "${kind}:name:$($object['name'])" }
    if (-not $nameMap.ContainsKey($key)) {
        $prefix = switch ($kind) {
            'client' { 'Client' }
            'device' { Get-DevicePrefix $object }
            'network' { 'Network' }
            'wifi' { 'Wifi' }
            'zone' { if ($object.metadata.origin -eq 'SYSTEM_DEFINED') { $object['name'] } else { 'Zone' } }
            'site' { 'Site' }
            default { 'Name' }
        }
        $nameMap[$key] = if ($kind -eq 'zone' -and $object.metadata.origin -eq 'SYSTEM_DEFINED') { $prefix } else { Get-Label $prefix }
    }
    $nameMap[$key]
}

function Convert-Node($node, [string] $kind) {
    if ($node -is [System.Collections.IDictionary]) {
        # Resolve the name first, while the original id is still there
        $newName = if ($node.ContainsKey('name') -and $node['name'] -is [string]) { Convert-Name $node $kind } else { $null }
        foreach ($key in @($node.Keys)) {
            $node[$key] = Convert-Node $node[$key] $kind
        }
        if ($null -ne $newName) { $node['name'] = $newName }
        return $node
    }
    if ($node -is [System.Collections.IList]) {
        for ($index = 0; $index -lt $node.Count; $index++) { $node[$index] = Convert-Node $node[$index] $kind }
        return , $node
    }
    if ($node -is [string]) {
        if ($node -match '^[0-9a-fA-F]{2}(:[0-9a-fA-F]{2}){5}$') { return Get-Mac $node }
        if ($node -match '^\d{1,3}(\.\d{1,3}){3}$') { return Get-Ip $node }
        if ($node -match '^[0-9a-fA-F]{8}-([0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}$') { return Get-Guid $node }
        if ($node -match '^[0-9a-f]{16}$') { return Get-Hex $node }
    }
    return $node
}

function Save-Json([string] $name, $content) {
    ($content | ConvertTo-Json -Depth 100) | Set-Content -Path (Join-Path $outputDirectory $name) -Encoding utf8
}

function Convert-List($items, [string] $kind) {
    $null = Convert-Node $items $kind
    [ordered]@{ offset = 0; limit = 200; count = $items.Count; totalCount = $items.Count; data = @($items) }
}

# Fetch everything first (GET only), strip secrets, then anonymize
$info = Get-Api '/v1/info'
$sites = @(Get-AllPages '/v1/sites')
$site = $sites | Where-Object { $_.internalReference -eq 'default' } | Select-Object -First 1
if (-not $site) { $site = $sites[0] }
$siteId = $site.id
$sitePath = "/v1/sites/$siteId"

$clients = @(Get-AllPages "$sitePath/clients")
$devices = @(Get-AllPages "$sitePath/devices")
$networks = @(Get-AllPages "$sitePath/networks")
$wifiBroadcasts = @(Get-AllPages "$sitePath/wifi/broadcasts")
$firewallZones = @(Get-AllPages "$sitePath/firewall/zones")
$deviceDetails = @{}; $deviceStatistics = @{}; $networkDetails = @{}
foreach ($device in $devices) {
    $deviceDetails[$device.id] = Get-Api "$sitePath/devices/$($device.id)"
    $deviceStatistics[$device.id] = Get-Api "$sitePath/devices/$($device.id)/statistics/latest"
}
foreach ($network in $networks) { $networkDetails[$network.id] = Get-Api "$sitePath/networks/$($network.id)" }

foreach ($raw in @($info, $sites, $clients, $devices, $networks, $wifiBroadcasts, $firewallZones, $deviceDetails.Values, $deviceStatistics.Values, $networkDetails.Values)) { Remove-Secrets $raw }

# Roles are decided on the original data
$gateway = $devices | Where-Object { (Get-DevicePrefix $_) -eq 'Gateway' } | Select-Object -First 1
$switch = $devices | Where-Object { $_.model -match 'PoE' -and (Get-DevicePrefix $_) -eq 'Switch' } | Select-Object -First 1
$accessPoint = $devices | Where-Object { (Get-DevicePrefix $_) -eq 'Access Point' } | Select-Object -First 1
$defaultNetwork = $networks | Where-Object { $_.default } | Select-Object -First 1
$iotNetwork = $networks | Where-Object { $_.name -match 'iot' } | Select-Object -First 1
$guestNetwork = $networks | Where-Object { $_.name -match 'guest' } | Select-Object -First 1

# Anonymizing changes the objects in place, so remember the original ids first
$deviceIds = @($devices | ForEach-Object { $_.id })
$networkIds = @($networks | ForEach-Object { $_.id })
$indexIds = [ordered]@{
    siteId = Get-Guid $siteId
    gateway = Get-Guid $gateway.id
    switch = Get-Guid $switch.id
    accessPoint = Get-Guid $accessPoint.id
    defaultNetwork = Get-Guid $defaultNetwork.id
    iotNetwork = Get-Guid $iotNetwork.id
    guestNetwork = Get-Guid $guestNetwork.id
}

# Anonymize. The list files go first so that names are numbered in list order.
Save-Json 'info.json' (Convert-Node $info 'info')
Save-Json 'sites.json' (Convert-List $sites 'site')
Save-Json 'clients.json' (Convert-List $clients 'client')
Save-Json 'devices.json' (Convert-List $devices 'device')
Save-Json 'networks.json' (Convert-List $networks 'network')
Save-Json 'wifi-broadcasts.json' (Convert-List $wifiBroadcasts 'wifi')
Save-Json 'firewall-zones.json' (Convert-List $firewallZones 'zone')
foreach ($deviceId in $deviceIds) {
    $id = Get-Guid $deviceId
    Save-Json "device-$id.json" (Convert-Node $deviceDetails[$deviceId] 'device')
    Save-Json "device-statistics-$id.json" (Convert-Node $deviceStatistics[$deviceId] 'device')
}
foreach ($networkId in $networkIds) {
    Save-Json "network-$(Get-Guid $networkId).json" (Convert-Node $networkDetails[$networkId] 'network')
}
Save-Json 'fixture-index.json' $indexIds
