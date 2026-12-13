param(
    [string]$Server = "wss://app.wxioi.fun:20520/_tunnel/ws",
    [string]$Name = "bubble",
    [string]$Local = "http://127.0.0.1:18520"
)

$ErrorActionPreference = "Stop"
$clientScript = Join-Path $PSScriptRoot "tunnel-client.py"

if (-not (Test-Path $clientScript)) {
    throw "未找到隧道客户端脚本: $clientScript"
}

Write-Host "正在启动 reverse-tunnel 客户端..." -ForegroundColor Cyan
Write-Host "  服务端: $Server"
Write-Host "  隧道名: $Name (公网入口: https://app.wxioi.fun:20520/t/$Name)"
Write-Host "  本地目标: $Local"
Write-Host ""

python $clientScript --server $Server --name $Name --local $Local
