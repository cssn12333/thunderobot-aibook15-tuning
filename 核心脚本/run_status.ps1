$ErrorActionPreference = 'Continue'
$Host.UI.RawUI.WindowTitle = '雷神 aibook 15 - 实时优化状态'
& (Join-Path $PSScriptRoot '一键开启日常优化.ps1') -Action Status
