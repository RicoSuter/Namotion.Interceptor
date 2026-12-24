<#
.SYNOPSIS
Regenerates the internal Kiota client for the UniFi Network integration API.

.DESCRIPTION
The spec is checked in under Client/Spec. Its file name carries the UniFi Network application version it was taken from.
To fetch a new spec, open https://<console>/proxy/network/api-docs/integration.json in a browser with a logged-in View Only session, save it as Client/Spec/unifi-network-integration-<version>.json, delete the old file and update $specPath below.

Kiota cannot use the spec as is, so a patched copy is written to a temp file first:
1. Integer or number schemas whose enum lists string values (the PoE port type) lose the enum, otherwise Kiota emits code that crashes at runtime.
2. Every operation gets 4XX and 5XX responses that reference the spec's "Error Message" schema, so the generated error type carries the API's code and message.
3. The explicit patch list below.

Requires the dotnet tool manifest (dotnet tool restore) and runs from any directory.
#>
$ErrorActionPreference = 'Stop'

$projectDirectory = Split-Path -Parent $PSScriptRoot
$specPath = Join-Path $PSScriptRoot 'Spec/unifi-network-integration-11.1.61.json'
$outputPath = Join-Path $PSScriptRoot 'Generated'
$repositoryRoot = (git -C $PSScriptRoot rev-parse --show-toplevel).Trim()

$spec = Get-Content -Raw $specPath | ConvertFrom-Json -Depth 100 -AsHashtable

# 1. Numeric schemas with string enum values
function Repair-NumericEnums($node, [string]$path) {
    if ($node -is [System.Collections.IDictionary]) {
        if ($node.ContainsKey('enum') -and $node['type'] -in @('integer', 'number') -and
            ($node['enum'] | Where-Object { $_ -is [string] })) {
            $node.Remove('enum')
            Write-Host "Patched $path"
        }
        foreach ($key in @($node.Keys)) {
            Repair-NumericEnums $node[$key] "$path/$key"
        }
    }
    elseif ($node -is [System.Collections.IList]) {
        for ($index = 0; $index -lt $node.Count; $index++) {
            Repair-NumericEnums $node[$index] "$path/$index"
        }
    }
}
Repair-NumericEnums $spec.components.schemas 'components/schemas'

# 2. Error responses on every operation
$errorSchemaName = 'Error Message'
if (-not $spec.components.schemas.ContainsKey($errorSchemaName)) {
    throw "Schema '$errorSchemaName' not found in the spec."
}
$errorResponse = @{
    description = 'Error'
    content = @{
        'application/json' = @{
            schema = @{ '$ref' = "#/components/schemas/$($errorSchemaName -replace ' ', '%20')" }
        }
    }
}
$methods = 'get', 'put', 'post', 'delete', 'patch'
foreach ($pathItem in $spec.paths.Values) {
    foreach ($method in $methods) {
        if ($pathItem.ContainsKey($method)) {
            $responses = $pathItem[$method].responses
            foreach ($code in '4XX', '5XX') {
                if (-not $responses.ContainsKey($code)) {
                    $responses[$code] = $errorResponse
                }
            }
        }
    }
}

# 3. Explicit patches. Add one with a line like:
#    $spec.components.schemas['SomeSchema'].properties['someProperty'].Remove('enum')
# and explain here why Kiota needs it.

$patchedPath = Join-Path ([System.IO.Path]::GetTempPath()) 'unifi-network-integration.patched.json'
$spec | ConvertTo-Json -Depth 100 | Set-Content -Path $patchedPath -Encoding utf8

Push-Location $repositoryRoot
try {
    dotnet tool restore
    dotnet tool run kiota generate -l CSharp -d $patchedPath -o $outputPath -n Namotion.Devices.UniFi.Client.Generated -c UniFiApiClient --type-access-modifier Internal --exclude-backward-compatible --clean-output
    if ($LASTEXITCODE -ne 0) { throw "kiota failed with exit code $LASTEXITCODE" }
}
finally {
    Pop-Location
}
