#!/usr/bin/env bash
# Run from a signed-in maintainer checkout. No cross-repository token in Actions.
set -euo pipefail
cd "$(dirname "$0")/.."
site=${1:?Usage: bash Installer/ship.sh ../site [--publish|--resume]}
mode=${2:---check}
[[ $# -le 2 && ( "$mode" == --check || "$mode" == --publish || "$mode" == --resume ) ]] || exit 2
repo=kingbood/ByteBridge-Tester
pages=kingbood/ByteBridge
version=$(sed -n 's|.*<Version>\([0-9.]*\)</Version>.*|\1|p' Tester/Tester.csproj)
[[ $version =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]
head=$(git rev-parse HEAD)
tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT
api() { gh api "repos/$1" --jq "$2"; }
# --resume is safe after the tester was pushed. It never pushes the tester twice.
if [[ $mode != --check ]]; then
  [[ $(git branch --show-current) == main && -z $(git status --porcelain) ]]
  [[ $(git remote get-url --all --push origin) == "https://github.com/$repo.git" ]]
  [[ $(git -C "$site" branch --show-current) == main && -z $(git -C "$site" status --porcelain) ]]
  [[ $(git -C "$site" remote get-url --all --push origin) == "https://github.com/$pages.git" ]]
  [[ $(git -C "$site" rev-parse HEAD) == "$(api "$pages/branches/main" '.commit.sha')" ]]
  if [[ $mode == --publish ]]; then
    git -c credential.helper= -c 'credential.helper=!gh auth git-credential' push origin "$head:refs/heads/main"
  fi
  [[ "$head" == "$(api "$repo/branches/main" '.commit.sha')" ]]
  for i in {1..30}; do
    run=$(api "$repo/actions/workflows/release.yml/runs?head_sha=$head&event=push" '.workflow_runs[0].id // empty')
    [[ -z $run ]] || break
    sleep 4
  done
  [[ $run =~ ^[0-9]+$ ]]
  echo "https://github.com/$repo/actions/runs/$run"
  # The Pages transfer overlaps the installed Windows tests. The release
  # job includes the Windows gate, real signature check and asset upload.
  for i in {1..150}; do
    result=$(api "$repo/actions/runs/$run/jobs?filter=latest" '[.jobs[]|select(.name=="release")][0].conclusion // "pending"')
    [[ $result == pending ]] || break
    sleep 8
  done
  [[ $result == success ]] || { echo "Release job $result. Pages untouched." >&2; exit 1; }
  [[ "$head" == "$(api "$repo/commits/v$version" '.sha')" ]]
fi
api "$repo/contents/stable.json?ref=updates" '.content' | base64 -d > "$tmp/stable.json"
dotnet run --project Checks -c Release -- --verify-stable "$tmp/stable.json" "$version"
if [[ $mode == --check ]]; then
  node Installer/sync-pages.mjs "$site" "$version"
  exit
fi
[[ $(git rev-parse HEAD) == "$head" && -z $(git status --porcelain) ]]
node Installer/sync-pages.mjs "$site" "$version" --publish
commit=$(git -C "$site" rev-parse HEAD)
for i in {1..55}; do
  state=$(api "$pages/pages/builds/latest" "if .commit==\"$commit\" then .status else \"pending\" end")
  [[ $state != errored ]] || exit 1
  [[ $state != built ]] || break
  sleep 6
done
[[ $state == built ]]
for asset in tester-release.json index.html ByteBridge-Setup.exe; do
  curl -fsSL --retry 3 --max-time 120 "https://kingbood.github.io/ByteBridge/$asset?v=$version" -o "$tmp/$asset"
  cmp "$site/$asset" "$tmp/$asset"
done
for i in {1..70}; do
  result=$(api "$repo/actions/runs/$run" '.conclusion // "pending"')
  [[ $result == pending ]] || break
  sleep 8
done
[[ $result == success ]] || { echo "Windows checks: $result. Release already public." >&2; exit 1; }
api "$repo/actions/runs/$run/jobs?filter=latest" '[.jobs[]|select((.name|startswith("installed (")) and .conclusion=="success")]|length' | grep -qx 2
echo "Verified $version on Windows and GitHub Pages"
