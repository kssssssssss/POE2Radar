<#
.SYNOPSIS
    Repeatable offline acceptance harness for POE2Radar Combat Refactor.
    Builds the solution, runs all offline unit/integration self-tests, runs the
    Act 1 combat matrix + paired seeds, runs the Phase 1 strict physics/projectile
    diagnostic suite, runs the Phase 4 full acceptance matrix (entry consistency,
    real full-file campaign_act1.js chain, blind seeds, feedback honesty, perf),
    verifies non-zero failure rejection via --inject-failure, and exits non-zero
    if ANY check fails. Never touches live PoE2 processes or production publish/.
#>
param(
    [string]$ReportDir = "docs\qa_reports\combat-refactor",
    [string]$Label = "combat_refactor_final"
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $repoRoot
try {
    New-Item -ItemType Directory -Force -Path $ReportDir | Out-Null
    $overlayDll = "src\POE2Radar.Overlay\bin\Debug\net10.0-windows\Overlay.dll"

    Write-Host "=== [1/9] Building POE2Radar.slnx ===" -ForegroundColor Cyan
    dotnet build POE2Radar.slnx
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed with exit code $LASTEXITCODE" }

    Write-Host "=== [2/9] Verifying Failure Gate (--inject-failure MUST fail specifically on NEG-GATE) ===" -ForegroundColor Cyan
    $negPath = Join-Path $ReportDir "verify_injected_failure_gate.json"
    & dotnet exec $overlayDll --qa-combat-bench $negPath "${Label}_neg_gate" --inject-failure | Out-Null
    $negExit = $LASTEXITCODE
    if ($negExit -eq 0) { throw "Failure gate BROKEN: --inject-failure returned 0!" }
    if (-not (Test-Path $negPath)) { throw "Failure gate did not persist JSON report before exiting!" }
    $negJson = Get-Content -LiteralPath $negPath -Raw | ConvertFrom-Json
    $negCase = $negJson.MatrixCases | Where-Object { $_.CaseId -eq "NEG-GATE" } | Select-Object -First 1
    if ($null -eq $negCase -or $negCase.PassedExpectation -ne $false) {
        throw "Failure gate BROKEN: exit code was $negExit but persisted report did NOT contain failed NEG-GATE case!"
    }
    Write-Host "  [PASS] Failure gate exited with code $negExit and specifically tripped NEG-GATE ($($negCase.ExpectationNote))" -ForegroundColor Green

    Write-Host "=== [3/9] Running Phase 1 Strict Physics & Projectile Suite ===" -ForegroundColor Cyan
    $p1Path = Join-Path $ReportDir "final_phase1_physics.json"
    & dotnet exec $overlayDll --qa-phase1-diagnostic $p1Path $Label
    if ($LASTEXITCODE -ne 0) { throw "Phase 1 physics suite FAILED with exit code $LASTEXITCODE" }

    Write-Host "=== [4/9] Running Act 1 Strict Combat Matrix & 12 Paired Seeds ===" -ForegroundColor Cyan
    $benchPath = Join-Path $ReportDir "final_act1_combat_bench.json"
    & dotnet exec $overlayDll --qa-combat-bench $benchPath $Label
    if ($LASTEXITCODE -ne 0) { throw "Act 1 combat benchmark FAILED with exit code $LASTEXITCODE" }

    Write-Host "=== [5/9] Running Phase 4 Full Acceptance Matrix (Entry, Act1 E2E, Blind Seeds, Perf) ===" -ForegroundColor Cyan
    $accPath = Join-Path $ReportDir "final_phase4_acceptance.json"
    & dotnet exec $overlayDll --qa-combat-refactor-acceptance $accPath $Label
    if ($LASTEXITCODE -ne 0) { throw "Phase 4 acceptance matrix FAILED with exit code $LASTEXITCODE" }

    Write-Host "=== [6/9] Running Reaudit 5-Item Incremental Fixes Suite (12 Checks + Lethal Multi-Zone + Multi-Act Smoke) ===" -ForegroundColor Cyan
    $fixPath = Join-Path $ReportDir "final_combat_reaudit_fixes.json"
    & dotnet exec $overlayDll --qa-combat-reaudit-fixes $fixPath $Label
    if ($LASTEXITCODE -ne 0) { throw "Combat reaudit fixes suite FAILED with exit code $LASTEXITCODE" }
    if (-not (Test-Path $fixPath)) { throw "Combat reaudit fixes suite did not persist JSON report!" }
    $fixJson = Get-Content -LiteralPath $fixPath -Raw | ConvertFrom-Json
    if (-not $fixJson.AllPassed -or $fixJson.PassedCount -ne $fixJson.TotalCount) {
        throw "Combat reaudit fixes JSON reported AllPassed=$($fixJson.AllPassed) ($($fixJson.PassedCount)/$($fixJson.TotalCount))"
    }

    Write-Host "=== [7/9] Running 5-System Build Progression & Continuous Act 1 Growth Suite ===" -ForegroundColor Cyan
    $growthPath = Join-Path $ReportDir "final_build_progression.json"
    $journeyPath = Join-Path $ReportDir "continuous_act1_growth_log.json"
    & dotnet exec $overlayDll --qa-build-progression $growthPath $Label $journeyPath
    if ($LASTEXITCODE -ne 0) { throw "Build progression suite FAILED with exit code $LASTEXITCODE" }
    if (-not (Test-Path $growthPath)) { throw "Build progression suite did not persist JSON report!" }
    if (-not (Test-Path $journeyPath)) { throw "Build progression suite did not persist continuous Act 1 journey log!" }
    $growthJson = Get-Content -LiteralPath $growthPath -Raw | ConvertFrom-Json
    if (-not $growthJson.AllPassed -or $growthJson.PassedCount -ne $growthJson.TotalCount) {
        throw "Build progression JSON reported AllPassed=$($growthJson.AllPassed) ($($growthJson.PassedCount)/$($growthJson.TotalCount))"
    }

    Write-Host "=== [8/9] Running Witch Infernalist 6-Act Retest, Isolation, 11 Minion Edge Cases, 3 Bosses & Full Act 1 Suite ===" -ForegroundColor Cyan
    $witchPath = Join-Path $ReportDir "final_witch_retest.json"
    $witchJourneyPath = Join-Path $ReportDir "continuous_witch_act1_journey.json"
    $witchBossPath = Join-Path $ReportDir "witch_act1_boss_before_after.json"
    & dotnet exec $overlayDll --qa-witch-retest $witchPath $Label $witchJourneyPath $witchBossPath
    if ($LASTEXITCODE -ne 0) { throw "Witch retest acceptance suite FAILED with exit code $LASTEXITCODE" }
    if (-not (Test-Path $witchPath)) { throw "Witch retest suite did not persist JSON report!" }
    if (-not (Test-Path $witchJourneyPath)) { throw "Witch retest suite did not persist continuous Witch Act 1 journey log!" }
    if (-not (Test-Path $witchBossPath)) { throw "Witch retest suite did not persist 3-boss before/after comparison!" }
    $witchJson = Get-Content -LiteralPath $witchPath -Raw | ConvertFrom-Json
    if (-not $witchJson.AllPassed -or $witchJson.PassedCount -ne $witchJson.TotalCount) {
        throw "Witch retest JSON reported AllPassed=$($witchJson.AllPassed) ($($witchJson.PassedCount)/$($witchJson.TotalCount))"
    }

    Write-Host "=== [9/9] Running Full Offline Self-Test Suite (Tests 01-62) ===" -ForegroundColor Cyan
    $selfLog = Join-Path $ReportDir "final_selftest_offline.txt"
    & dotnet exec $overlayDll --selftest-offline | Tee-Object -FilePath $selfLog | Select-Object -Last 14
    if ($LASTEXITCODE -ne 0) { throw "Offline self-test suite FAILED with exit code $LASTEXITCODE" }

    Write-Host ""
    Write-Host "=== ALL COMBAT REFACTOR, REAUDIT FIX, BUILD PROGRESSION & WITCH RETEST GATES PASSED (9/9) ===" -ForegroundColor Green
    exit 0
}
catch {
    Write-Error $_
    exit 1
}
finally {
    Pop-Location
}
