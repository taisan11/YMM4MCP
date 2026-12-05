param(
    [Parameter(Mandatory)][string]$Token,
    [uri]$Endpoint = 'http://127.0.0.1:58740/mcp'
)

$ErrorActionPreference = 'Stop'
$headers = @{
    Accept = 'application/json, text/event-stream'
    Authorization = "Bearer $Token"
}
$script:requestId = 0

function Send-Mcp($Method, $Arguments) {
    $script:requestId++
    $request = @{ jsonrpc = '2.0'; method = $Method; params = $Arguments }
    if ($Method -notlike 'notifications/*') { $request.id = $script:requestId }
    $response = Invoke-WebRequest -UseBasicParsing -Method Post -Uri $Endpoint -Headers $headers -TimeoutSec 20 `
        -ContentType 'application/json' -Body (ConvertTo-Json -InputObject $request -Depth 10 -Compress)

    if ($response.StatusCode -eq 202) { return }
    $body = $response.Content
    if ($response.Headers['Content-Type'] -like 'text/event-stream*') {
        $body = ($body -split '\r?\n' | Where-Object { $_ -like 'data: *' } |
            ForEach-Object { $_.Substring(6) } | Select-Object -Last 1)
    }
    $message = ConvertFrom-Json -InputObject $body
    if ($message.error) { throw $message.error.message }
    $message.result
}

function Invoke-Tool($Name, $Arguments = @{}) {
    $result = Send-Mcp 'tools/call' @{ name = $Name; arguments = $Arguments }
    if ($result.isError) { throw $result.content[0].text }
    if ($result.structuredContent) { return $result.structuredContent }
    ConvertFrom-Json -InputObject $result.content[0].text
}

function Assert-Rejected($RequestHeaders, $ExpectedCode) {
    $actualCode = try {
        (Invoke-WebRequest -UseBasicParsing -Uri $Endpoint -Headers $RequestHeaders -TimeoutSec 20).StatusCode
    } catch {
        if (-not $_.Exception.Response) { throw }
        [int]$_.Exception.Response.StatusCode
    }
    if ($actualCode -ne $ExpectedCode) { throw "Expected HTTP $ExpectedCode, got $actualCode" }
    "Rejected HTTP $ExpectedCode as expected"
}

Assert-Rejected @{} 401
Assert-Rejected @{ Authorization = $headers.Authorization; Origin = 'https://example.test' } 403

$initialized = Send-Mcp 'initialize' @{
    protocolVersion = '2025-11-25'
    clientInfo = @{ name = 'YMM4 MCP smoke test'; version = '1.0' }
    capabilities = @{}
}
$headers['MCP-Protocol-Version'] = $initialized.protocolVersion
Send-Mcp 'notifications/initialized' @{}
$tools = (Send-Mcp 'tools/list' @{}).tools.name
foreach ($name in 'get_project', 'list_scenes', 'list_items', 'seek', 'add_text', 'update_text', 'delete_text') {
    if ($name -notin $tools) { throw "Tool not listed: $name" }
}
"Listed tools: $($tools -join ', ')"

$project = Invoke-Tool 'get_project'
$scenes = Invoke-Tool 'list_scenes'
if (-not $project.version -or $project.activeScene.id -notin $scenes.scenes.id) { throw 'Active scene not found' }
"Read project in YMM4 $($project.version); $($project.sceneCount) scene(s)"

$added = Invoke-Tool 'add_text' @{ text = 'MCP smoke test'; frame = 5; length = 30; layer = 0 }
try {
    if ($added.frame -ne 5 -or $added.length -ne 30) { throw 'Unexpected text item placement' }
    Invoke-Tool 'update_text' @{ itemId = $added.id; text = 'MCP smoke test edited' } | Out-Null
    $items = Invoke-Tool 'list_items' @{ sceneId = $project.activeScene.id; limit = 200 }
    $item = $items.items | Where-Object { $_.id -eq $added.id }
    if ($item.text -ne 'MCP smoke test edited') { throw 'Edited text not found' }

    Invoke-Tool 'seek' @{ frame = 5 } | Out-Null
    if ((Invoke-Tool 'get_project').currentFrame -ne 5) { throw 'Unexpected playback position' }
    'Added, listed, updated and sought to text item'
} finally {
    Invoke-Tool 'delete_text' @{ itemId = $added.id } | Out-Null
}
if ($added.id -in (Invoke-Tool 'list_items' @{ limit = 200 }).items.id) { throw 'Text item was not removed' }
'Deleted text item'
