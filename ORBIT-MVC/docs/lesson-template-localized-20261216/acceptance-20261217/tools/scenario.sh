#!/usr/bin/env bash
# scenario.sh <host-scenario> <acceptance-phase>: starts the isolated host, runs one phase, stops that host (only its own PID).
E=/c/Projects/ORBIT-Verification/lessonprep-acceptance-20261217
"$E/tools/host.sh" "$1" & pid=$!
for i in $(seq 1 60); do c=$(curl -sk -o /dev/null -w "%{http_code}" https://localhost:5561/login); [ "$c" = 200 ] && break; sleep 2; done
echo "host $1 (pid $pid) login page: $c"
cd "$E/tools"; ORBIT_PW='C:\Users\user\Desktop\MasterPiece\MASTER PIECE\node_modules\playwright' \
ORBIT_ACCEPTANCE_PASSWORD_FILE='C:\Users\user\AppData\Local\Temp\claude\s\151165365243\scratchpad\acceptance-password.txt' node acceptance.cjs "$2"; rc=$?
kill $pid; wait $pid 2>/dev/null
for i in $(seq 1 15); do netstat -ano | grep -q ":5561 .*LISTEN" || break; sleep 1; done
netstat -ano | grep -q ":5561 .*LISTEN" && echo "WARNING: 5561 still listening" || echo "host stopped"
exit $rc
