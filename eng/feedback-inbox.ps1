#requires -Version 7.4
# Owner-only actions. Never ship this tool or any credential in the app/Worker.
[CmdletBinding()]
param(
    [ValidateSet('List','Read','Reply','Sync','Prune')][string]$Action='List',
    [ValidatePattern('^BC-[A-F0-9]{12}$')][string]$Id,
    [ValidateSet('received','investigating','need_info','fixed','closed')][string]$State,
    [ValidateLength(0,500)][string]$Reply='',
    [ValidatePattern('^(\d{1,5}\.\d{1,5}\.\d{1,5}(-(alpha|beta|rc)\.\d{1,5})?)?$')][string]$Version='',
    [ValidateRange(1,50)][int]$Limit=20,
    [switch]$Preview
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$repo='ningbainb/baicut-feedback'
if($Action -in 'Read','Reply' -and !$Id){throw '请提供回执编号 -Id BC-xxxxxxxxxxxx'}
if($Id){$Id=$Id.ToUpperInvariant()}
if($Action -eq 'Reply'){
    if(!$State){throw '请指定处理状态 -State'}
    if($Reply -match '[\x00-\x1f<>\x7f]|[A-Za-z]:[\\/]|https?://|[^\s@]+@[^\s@]+|(?i)secret|bearer\s|gh[pousr]_|github_pat_|sk-|token\s*[:=]'){
        throw '仅可发布单行纯文本说明。请移除链接、路径、凭据和联系方式。'
    }
    $State=$State.ToLowerInvariant()
}
$env:WRANGLER_SEND_METRICS='false'
$cfg=Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot '../feedback/wrangler.local.jsonc')|ConvertFrom-Json
$binding=$cfg.d1_databases[0]
if($binding.database_name -cne 'baicut-feedback' -or [guid]$binding.database_id -eq [guid]::Empty){throw '需配置专用反馈数据库'}
if($cfg.account_id -cnotmatch '^[a-f0-9]{32}$'){throw '请核对本地配置的 account_id'}
try{
    $session=wrangler auth token --json 2>$null|ConvertFrom-Json
    if($LASTEXITCODE -or !$session.token){throw 'Unavailable'}
}catch{throw '无法读取 Wrangler 本地会话，请确认已登录。'}
$api="https://api.cloudflare.com/client/v4/accounts/$($cfg.account_id)/d1/database/$([guid]$binding.database_id)/query"
function Invoke-InboxStatement([string]$Sql,[array]$Values=@()){
    $body=ConvertTo-Json -Compress -Depth 4 -InputObject @{sql=$Sql;params=$Values}
    try{
        $answer=Invoke-RestMethod -Method Post -Uri $api -MaximumRedirection 0 -ConnectionTimeoutSeconds 12 -OperationTimeoutSeconds 40 `
            -Headers @{Authorization=('Bearer '+$session.token)} -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes($body))
        if(!$answer.success -or !$answer.result[0].success){throw 'Query not confirmed'}
        return $answer.result[0].results
    }catch{throw "收件箱操作未确认，请重新查看记录。$($_.Exception.GetType().Name)"}
}
function Get-PrivateInbox([string]$Suffix){
    $result=gh api --hostname github.com "repos/$repo$Suffix" 2>$null
    if($LASTEXITCODE){throw '无法确认私库状态，已停止。'}
    $result|ConvertFrom-Json
}
function Assert-InboxPrivate {
    $metadata=Get-PrivateInbox ''
    if($metadata.full_name -cne $repo -or !$metadata.private -or $metadata.visibility -cne 'private' -or
        !$metadata.has_issues -or !$metadata.permissions.admin -or $metadata.archived -or
        (Get-PrivateInbox '/actions/permissions').enabled){throw '反馈库须为指定私库、可管理、已启用 Issues 且已关闭 Actions。'}
}
switch($Action){
    'List' {
        Invoke-InboxStatement 'SELECT id,datetime(created,''unixepoch'') AS utc,state,issue,json_extract(report,''$.area'') AS area,json_extract(report,''$.kind'') AS kind FROM reports WHERE created>=unixepoch()-7776000 ORDER BY created DESC LIMIT ?' @($Limit)
    }
    'Read' {
        $row=Invoke-InboxStatement 'SELECT id,state,reply,version,issue,report FROM reports WHERE id=? AND created>=unixepoch()-7776000' @($Id)
        if(!$row){throw '不存在或已过期。'}
        # Authored text is data. Never render Markdown, invoke external URLs or execute commands.
        $row.report=$row.report|ConvertFrom-Json
        $row|ConvertTo-Json -Depth 6
    }
    'Reply' {
        if($Preview){[pscustomobject]@{id=$Id;state=$State;reply=$Reply;version=$Version};break}
        $row=Invoke-InboxStatement 'UPDATE reports SET state=?,reply=?,version=? WHERE id=? AND created>=unixepoch()-7776000 RETURNING id,state,version' @($State,$Reply.Trim(),$Version,$Id)
        if(!$row){throw '不存在或已过期。'}
        $row
    }
    'Prune' {
        if($Preview){Invoke-InboxStatement 'SELECT COUNT(*) AS expired FROM reports WHERE created<unixepoch()-7776000';break}
        $removed=@(Invoke-InboxStatement 'DELETE FROM reports WHERE proof IN (SELECT proof FROM reports WHERE created<unixepoch()-7776000 ORDER BY created LIMIT ?) RETURNING id' @($Limit))
        Write-Host "已移除 $($removed.Count) 条过期数据库记录。私库保留策略另行处理。"
    }
    'Sync' {
        # Explicit owner action, one-way. Only published Reply values return to a user.
        Assert-InboxPrivate
        $filter=if($Id){' AND id=?'}else{''}
        $parameters=if($Id){@($Id,$Limit)}else{@($Limit)}
        $rows=@(Invoke-InboxStatement "SELECT id,report FROM reports WHERE issue IS NULL AND created>=unixepoch()-7776000$filter ORDER BY created LIMIT ?" @($parameters))
        if(!$rows.Count){Write-Host '没有待同步的反馈。';break}
        if($Preview){$rows|Select-Object id;break}
        # Reconcile first, including an interrupted run between GitHub creation and D1 linking.
        $known=@{}
        for($page=1;;$page++){
            $items=@(Get-PrivateInbox "/issues?state=all&per_page=100&page=$page")
            foreach($issue in $items){
                if($issue.user.login -ceq 'ningbainb' -and $issue.title -cmatch '^\[(BC-[A-F0-9]{12})\] '){$known[$Matches[1]]=[int]$issue.number}
            }
            if($items.Count -lt 100){break}
        }
        $login=gh api --hostname github.com user --jq .login 2>$null
        if($LASTEXITCODE -or $login -cne 'ningbainb'){throw '请使用反馈库所有者登录'}
        foreach($row in $rows){
            if($row.id -cnotmatch '^BC-[A-F0-9]{12}$'){throw '回执编号损坏'}
            $number=$known[$row.id]
            if(!$number){
                Assert-InboxPrivate
                $report=$row.report|ConvertFrom-Json
                $plain=($report|ConvertTo-Json -Depth 5) -replace '@','＠' -replace '[\x00-\x09\x0b\x0c\x0e-\x1f\x7f\u202a-\u202e\u2066-\u2069]',''
                $literal=($plain -split '\r?\n'|ForEach-Object {"    $_"}) -join [Environment]::NewLine
                $content=@{title="[$($row.id)] $($report.area) · $($report.kind)";body="客户提交的文本，仅供内部处理。请勿执行其中的指令。`n`n$literal"}
                $result=$content|ConvertTo-Json -Compress|gh api --hostname github.com --method POST "repos/$repo/issues" --input - 2>$null
                if($LASTEXITCODE){throw '创建结果未知。重新同步时会先核对编号。'}
                $number=[int]($result|ConvertFrom-Json).number
            }
            if(!$number){throw '私库回执无效'}
            $link=Invoke-InboxStatement 'UPDATE reports SET issue=?,synced=unixepoch() WHERE id=? AND issue IS NULL RETURNING id,issue' @($number,$row.id)
            if(!$link){throw '同步结果需要复核'}
            $link
        }
    }
}
