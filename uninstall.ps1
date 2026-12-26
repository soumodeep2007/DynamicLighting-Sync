$ErrorActionPreference = 'Continue'

Write-Host "Removing DynamicLighting Sync MSIX package..." -ForegroundColor Cyan
Get-AppxPackage -Name 'DynamicLightingSync' | Remove-AppxPackage

Write-Host "Removing startup registry key if present..." -ForegroundColor Cyan
Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'DynamicLightingSync' -ErrorAction SilentlyContinue

Write-Host "Removing self-signed DynamicLightingSyncDev certificates..." -ForegroundColor Cyan
Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -eq 'CN=DynamicLightingSyncDev' } | Remove-Item -ErrorAction SilentlyContinue

$isAdmin = (New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if ($isAdmin) {
    Get-ChildItem Cert:\LocalMachine\TrustedPeople | Where-Object { $_.Subject -eq 'CN=DynamicLightingSyncDev' } | Remove-Item -ErrorAction SilentlyContinue
    Get-ChildItem Cert:\LocalMachine\Root | Where-Object { $_.Subject -eq 'CN=DynamicLightingSyncDev' } | Remove-Item -ErrorAction SilentlyContinue
} else {
    $cmd = "Get-ChildItem Cert:\LocalMachine\TrustedPeople | Where-Object { `$_.Subject -eq 'CN=DynamicLightingSyncDev' } | Remove-Item -ErrorAction SilentlyContinue; Get-ChildItem Cert:\LocalMachine\Root | Where-Object { `$_.Subject -eq 'CN=DynamicLightingSyncDev' } | Remove-Item -ErrorAction SilentlyContinue"
    Start-Process powershell -Verb RunAs -Wait -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-Command', $cmd)
}

Write-Host "Uninstall complete." -ForegroundColor Green
