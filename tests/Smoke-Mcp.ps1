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
        -ContentType 'application/json; charset=utf-8' -Body (ConvertTo-Json -InputObject $request -Depth 60 -Compress)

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
$expected = 'get_project', 'list_scenes', 'list_items', 'seek', 'get_item', 'list_item_types',
    'get_item_template', 'list_effect_types', 'get_effect_template', 'describe_type', 'add_item',
    'update_item', 'delete_item', 'get_preview_screenshot'
foreach ($name in $expected) {
    if ($name -notin $tools) { throw "Tool not listed: $name" }
}
if ($tools.Count -ne $expected.Count) { throw "Unexpected tools: $($tools -join ', ')" }
"Listed tools: $($tools -join ', ')"

$project = Invoke-Tool 'get_project'
$scenes = Invoke-Tool 'list_scenes'
if (-not $project.version -or $project.activeScene.id -notin $scenes.scenes.id) { throw 'Active scene not found' }
"Read project in YMM4 $($project.version); $($project.sceneCount) scene(s)"

$types = (Invoke-Tool 'list_item_types').types
$effects = (Invoke-Tool 'list_effect_types').types
$videoEffects = @($effects | Where-Object kind -eq 'video')
$audioEffects = @((Invoke-Tool 'list_effect_types' @{ kind = 'audio' }).types)
if (-not $videoEffects.Count -or -not $audioEffects.Count -or @($audioEffects | Where-Object kind -ne 'audio').Count -or
    $videoEffects.Count + $audioEffects.Count -ne $effects.Count) { throw 'Invalid effect registry or filter' }
"Discovered $($videoEffects.Count) video and $($audioEffects.Count) audio effects"
$blur = $videoEffects | Where-Object { $_.'$type' -like '*.GaussianBlurEffect, *' } | Select-Object -First 1
if (-not $blur.name -or -not $blur.categories) { throw 'Gaussian blur effect metadata missing' }
$template = Invoke-Tool 'get_effect_template' @{ type = $blur.'$type' }
$audioTemplate = Invoke-Tool 'get_effect_template' @{ type = $audioEffects[0].'$type' }
if ($template.kind -ne 'video' -or $template.effect.'$type' -ne $blur.'$type' -or
    $audioTemplate.kind -ne 'audio' -or $audioTemplate.effect.'$type' -ne $audioEffects[0].'$type') {
    throw 'Invalid native effect template'
}
$description = Invoke-Tool 'describe_type' @{ type = $blur.'$type' }
$blurField = $description.fields | Where-Object name -eq 'Blur'
$textDescription = Invoke-Tool 'describe_type' @{ type = 'TextItem' }
if (-not $blurField.animatable -or $blurField.sliderMin -ne 0 -or $blurField.sliderMax -ne 50 -or
    -not $blurField.displayName -or 'Text' -notin $textDescription.fields.name -or
    'Label' -in $textDescription.fields.name) { throw 'Unexpected native field metadata' }
"Described TextItem and Gaussian blur JSON fields"
$frame = (Invoke-Tool 'get_project').activeScene.length + 1
$placement = 0
foreach ($type in 'TextItem', 'ShapeItem', 'EffectItem', 'GroupItem') {
    if ($type -notin $types.name) { throw "Item type not listed: $type" }
    $native = (Invoke-Tool 'get_item_template' @{ type = $type }).item
    $native.Frame = $frame
    $native.Layer = $placement++
    $native.Length = 60
    if ($type -eq 'TextItem') { $native.Text = 'MCP smoke test' }
    $created = Invoke-Tool 'add_item' @{ item = $native }
    try {
        $before = Invoke-Tool 'get_item' @{ itemId = $created.id }
        if ($before.item.'$type' -ne $native.'$type' -or $before.item.Frame -ne $frame -or
            $before.item.Layer -ne $native.Layer -or $before.item.Length -ne $native.Length) {
            throw "Native $type round-trip changed type or placement"
        }
        $patch = @{ Remark = "MCP edited $type" }
        if ($type -eq 'TextItem') { $patch.Text = 'MCP smoke test edited' }
        if ($type -eq 'ShapeItem') { $patch.ShapeParameter = @{ Size = @{ Values = @(@{ Value = 220 }) } } }
        $changed = Invoke-Tool 'update_item' @{ itemId = $created.id; patch = $patch }
        $after = (Invoke-Tool 'get_item' @{ itemId = $created.id }).item
        if ($changed.id -ne $created.id -or $after.Remark -ne $patch.Remark -or $after.'$type' -ne $native.'$type') {
            throw "Native $type update changed ID or type, or did not apply the patch"
        }
        if ($type -eq 'TextItem') {
            $items = Invoke-Tool 'list_items' @{ sceneId = $project.activeScene.id; limit = 200 }
            $item = $items.items | Where-Object { $_.id -eq $created.id }
            if ($before.item.Text -ne $native.Text -or $after.Text -ne $patch.Text -or $item.text -ne $patch.Text) {
                throw 'Native text body not found'
            }
            Invoke-Tool 'seek' @{ frame = $frame } | Out-Null
            if ((Invoke-Tool 'get_project').currentFrame -ne $frame) { throw 'Unexpected playback position' }
            'Added, listed, updated and sought to text item using generic tools'

            $group = 1 + ((Invoke-Tool 'list_items' @{ limit = 200 }).total)
            $grouped = Invoke-Tool 'update_item' @{ itemId = $created.id; patch = @{ Group = $group } }
            $grouped.item.Layer = 1
            $copy = Invoke-Tool 'add_item' @{ item = $grouped.item }
            try {
                if ($copy.item.Group -ne 0 -or
                    (Invoke-Tool 'get_item' @{ itemId = $created.id }).item.Group -ne $group) {
                    throw 'Adding a copy must not join or change the source group'
                }
                'Adding a grouped item as JSON did not join its source group'
            } finally {
                Invoke-Tool 'delete_item' @{ itemId = $copy.id } | Out-Null
                Invoke-Tool 'update_item' @{ itemId = $created.id; patch = @{ Group = 0 } } | Out-Null
            }
        }
        if ($type -eq 'ShapeItem') {
            if ($after.ShapeParameter.Size.Values[0].Value -ne 220 -or
                $before.item.ShapeParameter.'$type' -ne $after.ShapeParameter.'$type') { throw 'Shape size patch was not applied' }
            Invoke-Tool 'seek' @{ frame = $frame } | Out-Null
            $withoutEffect = (Send-Mcp 'tools/call' @{ name = 'get_preview_screenshot'; arguments = @{} }).content[0]
            $template.effect.Blur.Values[0].Value = 45
            Invoke-Tool 'update_item' @{ itemId = $created.id; patch = @{ VideoEffects = @($template.effect) } } | Out-Null
            $applied = (Invoke-Tool 'get_item' @{ itemId = $created.id }).item.VideoEffects[0]
            if ($applied.'$type' -ne $template.effect.'$type' -or $applied.Blur.Values[0].Value -ne 45) {
                throw 'Native effect did not round-trip on the shape'
            }
            $image = (Send-Mcp 'tools/call' @{ name = 'get_preview_screenshot'; arguments = @{} }).content[0]
            if ($image.type -ne 'image' -or $image.mimeType -ne 'image/png') { throw "Expected MCP PNG, got $($image.text)" }
            if ($image.data -eq $withoutEffect.data) { throw 'Gaussian blur did not change rendered preview' }
            $png = [Convert]::FromBase64String($image.data)
            if ([BitConverter]::ToString($png, 0, 8) -ne '89-50-4E-47-0D-0A-1A-0A') { throw 'Invalid PNG signature' }
            function Read-PngDimension($Offset) {
                [Net.IPAddress]::NetworkToHostOrder([BitConverter]::ToInt32($png, $Offset))
            }
            if ((Read-PngDimension 16) -ne $project.activeScene.width -or (Read-PngDimension 20) -ne $project.activeScene.height) {
                throw 'PNG dimensions do not match the project'
            }
            "Returned image/png from the YMM4 preview ($($png.Length) bytes)"
            'Applied native Gaussian blur JSON and verified a changed preview'
        }
        "Round-tripped and patched native $type JSON"
    } finally {
        $deleted = Invoke-Tool 'delete_item' @{ itemId = $created.id }
        if (-not $deleted.deleted -or $deleted.itemId -ne $created.id -or
            $created.id -in (Invoke-Tool 'list_items' @{ limit = 200 }).items.id) { throw "$type was not removed" }
    }
}

$native = @{ '$type' = 'System.Object, System.Private.CoreLib'; Frame = $frame; Length = 60; Layer = 0 }
$rejected = Send-Mcp 'tools/call' @{ name = 'add_item'; arguments = @{ item = $native } }
if (-not $rejected.isError -or $rejected.content[0].text -notlike '*Unsupported YMM4 type*') {
    throw 'An unrelated CLR type was not rejected'
}
'Rejected a non-YMM4 JSON type'
