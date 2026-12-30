# PreToolUse guard: forces a human confirmation prompt for every command that can change Azure.
# Read-only commands (list/show/what-if/validate/bicep build) and Azure DevOps Boards/Repos pass through.
$ErrorActionPreference = 'Stop'
try { $evt = [Console]::In.ReadToEnd() | ConvertFrom-Json } catch { exit 0 }

$tool   = [string]$evt.tool_name
$reason = $null

# HARD DENY (human decision 2026-10-05, FEAT-002): agents must never read Key Vault secret VALUES.
# Listing names/metadata stays allowed; the human sets and reads values outside Claude.
$kvSecretRead = '(?i)(\baz\s+keyvault\s+secret\s+(show|download|backup)\b|vault\.azure\.net/+secrets|\bGet-AzKeyVaultSecret\b|\bGet-Secret\b)'
$denyReason   = $null
if ($tool -in @('Bash', 'PowerShell')) {
    if ([string]$evt.tool_input.command -match $kvSecretRead) { $denyReason = 'Reading Azure Key Vault secret values is blocked for agents (FEAT-002 / human decision 2026-10-05). The human reads or sets secret values outside Claude.' }
}
elseif ($tool -match '(?i)^mcp__.*azure') {
    $mcpText = "$tool " + ($evt.tool_input | ConvertTo-Json -Depth 6 -Compress)
    if ($mcpText -match '(?i)keyvault' -and $mcpText -match '(?i)secret' -and $mcpText -match '(?i)(_get|"get"|\bget\b|show|value|download|backup)') {
        $denyReason = 'Reading Azure Key Vault secret values via MCP is blocked for agents (FEAT-002 / human decision 2026-10-05).'
    }
}
if ($denyReason) {
    @{ hookSpecificOutput = @{
        hookEventName            = 'PreToolUse'
        permissionDecision       = 'deny'
        permissionDecisionReason = $denyReason
    } } | ConvertTo-Json -Depth 5 -Compress
    exit 0
}

$mutatingVerbs = '\b(create|delete|update|set|deploy|start|stop|restart|purge|assign|add|remove|import|swap|scale|up|apply|run|invoke|reset|regenerate|renew|restore|failover|upgrade|lock|unlock|grant|revoke|rotate|move|enable|disable)\b'
$safeAz        = '^\s*az\s+(boards|repos|devops|login|logout|config|extension|version|bicep|account\s+(show|list|set))\b'
$readOnly      = '\b(what-if|validate|list|show|get-[a-z-]+|exists|check-name)\b'

function Test-Segment([string]$s) {
    if ($s -match '(?i)^\s*(sudo\s+)?az\s') {
        if ($s -match "(?i)$safeAz") { return $false }
        if ($s -match '(?i)\b(what-if|validate)\b') { return $false }
        if ($s -match "(?i)$mutatingVerbs") { return $true }
        if ($s -match '(?i)\baz\s+rest\b' -and $s -notmatch '(?i)--method\s+get\b') { return $true }
        return $false
    }
    if ($s -match '(?i)^\s*azd\s+(up|provision|deploy|down|hooks\s+run)\b') { return $true }
    if ($s -match '(?i)^\s*terraform\s+(apply|destroy|import)\b')           { return $true }
    if ($s -match '(?i)^\s*pulumi\s+(up|destroy)\b')                         { return $true }
    if ($s -match '(?i)\b(New|Remove|Set|Update|Start|Stop|Restart|Publish|Grant|Revoke|Move|Invoke)-Az[A-Za-z]+') { return $true }
    if ($s -match '(?i)\bcurl\b.*management\.azure\.com' -and $s -match '(?i)-X\s*(PUT|POST|PATCH|DELETE)') { return $true }
    return $false
}

if ($tool -in @('Bash', 'PowerShell')) {
    $cmd = [string]$evt.tool_input.command
    foreach ($seg in ($cmd -split '&&|\|\||;|\r?\n|\|')) {
        if (Test-Segment $seg) { $reason = "Azure change detected: '$($seg.Trim())'. Requires your approval (AI Factory rule)."; break }
    }
}
elseif ($tool -match '(?i)^mcp__azure-devops__') {
    # Work items / repos / PRs are part of the normal factory flow; running pipelines can deploy -> ask.
    if ($tool -match '(?i)pipeline' -and $tool -match '(?i)(run|queue|trigger|start)') {
        $reason = "Azure DevOps pipeline run '$tool' may deploy to Azure. Requires your approval (AI Factory rule)."
    }
}
elseif ($tool -match '(?i)^mcp__.*azure') {
    $readOnlyTools = '(?i)(documentation|bestpractices|bicepschema|pricing|subscription_list|group_list|group_resource_list|cloudarchitect|wellarchitected|applens|resourcehealth|advisor)$'
    if ($tool -notmatch $readOnlyTools) {
        $sub = [string]$evt.tool_input.command      # namespace-mode router: e.g. storage_account_create
        if ([string]::IsNullOrEmpty($sub)) { $sub = $tool }
        if ($sub -match "(?i)(^|_)(create|delete|update|set|deploy|start|stop|restart|purge|assign|add|remove|import|swap|scale|apply|run|invoke|reset|regenerate|restore|upgrade|lock|grant|revoke|rotate|move|enable|disable|put|send|publish)(_|$)") {
            $reason = "Azure MCP call '$tool' may change Azure resources. Requires your approval (AI Factory rule)."
        }
    }
}

if ($reason) {
    @{ hookSpecificOutput = @{
        hookEventName            = 'PreToolUse'
        permissionDecision       = 'ask'
        permissionDecisionReason = $reason
    } } | ConvertTo-Json -Depth 5 -Compress
}
exit 0
