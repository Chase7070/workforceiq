#!/bin/zsh
# Starts the .NET service (5100) and the website (3100). Press Control-C to stop both.
# Usage: ./scripts/start.sh [database]. A new database is created and filled with demo data. Existing data is never changed.
set -e
cd "${0:A:h}/.."
export PATH="/opt/homebrew/bin:$PATH"
for port in 5100 3100; do
  if lsof -nP -iTCP:$port -sTCP:LISTEN >/dev/null; then echo "Port $port is already in use. Close that program first."; exit 1; fi
done
database=${1:-workforceiq_demo}
[[ $database =~ '^[a-z_0-9]+$' && $database != workforceiq_test ]] || { echo "Use a name with small letters, numbers and underscores. workforceiq_test is only for tests."; exit 1; }
if ! psql -d postgres -Atc "select 1 from pg_database where datname = '$database'" | grep -q 1; then
  createdb "$database"
  echo "Created the database $database. Filling it with demo data takes about half a minute."
fi
export ConnectionStrings__Core="Host=127.0.0.1;Database=$database"
[[ -d web/node_modules ]] || (cd web && npm ci)
(cd web && npx next build >/dev/null)
dotnet build backend/src/WorkforceIQ.Api -v quiet --nologo
api= web=
stop() { trap - EXIT INT TERM; for p in $web $api; do kill $p 2>/dev/null || true; done; wait; }
trap stop EXIT
trap 'stop; exit 130' INT TERM
(cd backend/src/WorkforceIQ.Api && ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://localhost:5100 exec dotnet bin/Debug/net10.0/WorkforceIQ.Api.dll) & api=$!
until curl -fs http://localhost:5100/api/v1/health >/dev/null; do
  kill -0 $api 2>/dev/null || { echo "The service could not start. The reason is in the lines above."; exit 1; }
  sleep 1
done
echo "Open http://localhost:3100"
(cd web && exec node node_modules/next/dist/bin/next start -H localhost -p 3100) & web=$!
wait $web
