[CmdletBinding()]
param(
    [Parameter(Position=0)]
    [ValidateSet('我走了','我离开了','我回来了','状态')]
    [string]$Signal='状态'
)
$ErrorActionPreference='Stop'
$exe=Join-Path $PSScriptRoot 'AwayGuard.exe'
function Get-AwayGuardState {
    $status=Start-Process -FilePath $exe -WorkingDirectory $PSScriptRoot -ArgumentList '/status' -WindowStyle Hidden -PassThru -Wait
    return $status.ExitCode
}
$messages=@{
    0='离席保护已打开，目前未布防。'
    1='离席保护未运行。'
    2='离席保护正在启动，尚未确认遮罩。'
    10='已启用离席保护，屏幕遮罩已显示。'
    11='已检测到输入，正在显示警告。'
    12='已检测到持续操作，正在尝试拍照。'
    13='已请求 Windows 锁屏，等待系统确认。'
    14='Windows 会话已经锁定。请在电脑上解锁后查看报告。'
    15='尚未确认系统锁定，正在重试。请直接按 Win + L。'
    16='正在等待 Windows Hello 验证，请在这台电脑上确认身份。'
}
$code=Get-AwayGuardState
if ($Signal -in @('我走了','我离开了') -and $code -in @(0,1,2)) {
    $request=Start-Process -FilePath $exe -WorkingDirectory $PSScriptRoot -ArgumentList '/away' -PassThru
    $limit=[DateTime]::UtcNow.AddSeconds(6)
    do {
        Start-Sleep -Milliseconds 250
        $code=Get-AwayGuardState
    } while (($code -in @(0,1,2)) -and [DateTime]::UtcNow -lt $limit)
    if ($code -eq 10) {
        Start-Sleep -Milliseconds 950
        $code=Get-AwayGuardState
    }
    if ($code -notin @(10,11,12,13,14,15,16)) { Write-Warning '未能确认离席保护，请直接按 Win + L。' }
} elseif ($Signal -eq '我回来了' -and $code -in @(10,11)) {
    $request=Start-Process -FilePath $exe -WorkingDirectory $PSScriptRoot -ArgumentList '/return' -WindowStyle Hidden -PassThru -Wait
    if ($request.ExitCode -ne 0) { Write-Warning '无法发送返回信号。请在本机按 Win + L 后解锁。' }
    $limit=[DateTime]::UtcNow.AddSeconds(5)
    do {
        Start-Sleep -Milliseconds 250
        $code=Get-AwayGuardState
    } while (($code -in @(10,11,12,13)) -and [DateTime]::UtcNow -lt $limit)
}
if ($messages.ContainsKey($code)) { $messages[$code] }
else { throw "无法确认离席保护状态，返回码为 $code。" }
