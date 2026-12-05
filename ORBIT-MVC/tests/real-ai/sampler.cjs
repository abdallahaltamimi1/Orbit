// Resource sampler for the real-model runs: every few seconds it appends one CSV line with the time, the memory used by all
// Ollama processes (MB), total CPU load (%), free system memory (MB) and the GPU load/memory (nvidia-smi, if present).
//   node tests/real-ai/sampler.cjs <output.csv>      (stop it with Ctrl+C or by killing the process)
const { spawn } = require('node:child_process');
const fs = require('node:fs');
const out = process.argv[2];
if (!out) throw new Error('pass the output csv path');
fs.writeFileSync(out, 'time,ollama_mb,cpu_percent,free_mb,gpu_percent,gpu_mb\n');
const loop = `
while ($true) {
  $p = Get-Process | Where-Object { $_.ProcessName -match 'ollama|llama-server' }
  $mem = [math]::Round((($p | Measure-Object WorkingSet64 -Sum).Sum) / 1MB)
  $cpu = (Get-CimInstance Win32_PerfFormattedData_PerfOS_Processor -Filter "Name='_Total'").PercentProcessorTime
  $free = [math]::Round((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory / 1024)
  $gpu = (nvidia-smi --query-gpu=utilization.gpu,memory.used --format=csv,noheader,nounits 2>$null) -replace ' ', ''
  if (-not $gpu) { $gpu = ',' }
  "{0},{1},{2},{3},{4}" -f (Get-Date -Format o), $mem, $cpu, $free, $gpu
  Start-Sleep -Seconds 2
}`;
const child = spawn('powershell', ['-NoProfile', '-Command', loop], { stdio: ['ignore', 'pipe', 'inherit'] });
child.stdout.on('data', (chunk) => fs.appendFileSync(out, chunk.toString().replace(/\r/g, '')));
process.on('SIGINT', () => { child.kill(); process.exit(0); });
