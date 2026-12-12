# Recalcula las métricas sin juez de las ejecuciones que cita la memoria (E1-E5 y las repeticiones de E3, E4 y E5).
# Uso: cd eval\ragas; powershell -ExecutionPolicy Bypass -File judge_free_all.ps1
$ErrorActionPreference = 'Stop'
$runs = @(
  @{ Id = '20261212-020114'; Dataset = '..\dataset' },        # E1, 17 documentos
  @{ Id = '20261212-015806'; Dataset = '..\dataset' },        # E2, 200 documentos
  @{ Id = '20261211-233023'; Dataset = '..\dataset' },        # E3, colección completa
  @{ Id = '20261211-233400'; Dataset = '..\dataset-sizes' },  # E4, batería variada
  @{ Id = '20261211-233932'; Dataset = '..\dataset-e5' },     # E5, preguntas con pasaje de referencia
  @{ Id = '20261211-235037'; Dataset = '..\dataset' },        # E3, repetición 2
  @{ Id = '20261212-001106'; Dataset = '..\dataset' },        # E3, repetición 3
  @{ Id = '20261211-235431'; Dataset = '..\dataset-sizes' },  # E4, repetición 2
  @{ Id = '20261212-001446'; Dataset = '..\dataset-sizes' },  # E4, repetición 3
  @{ Id = '20261212-000015'; Dataset = '..\dataset-e5' },     # E5, repetición 2
  @{ Id = '20261212-002036'; Dataset = '..\dataset-e5' }      # E5, repetición 3
)
foreach ($r in $runs) {
  Write-Host "== $($r.Id)"
  uv run python judge_free.py "..\runs\$($r.Id)" --dataset $r.Dataset
  if ($LASTEXITCODE -ne 0) { throw "judge_free.py falló en $($r.Id)" }
}
