#!/usr/bin/env bash
set -euo pipefail
shopt -s inherit_errexit
root=$(git rev-parse --show-toplevel)
cd "${root}"
die() {
  printf '%s\n' "$1" >&2
  exit 1
}
require_tool() { command -v "$1" >/dev/null || die "$1 is missing. Install it and add it to PATH."; }
[[ -f .github/lint/vendored-paths.txt ]] || die '.github/lint/vendored-paths.txt is missing. Run Install-Lint again.'
files=$(mktemp)
leak_config=$(mktemp)
trap 'rm -f -- "${files}" "${leak_config}"' EXIT
lists=(.github/lint/vendored-paths.txt)
[[ ! -f .github/lint/vendored-paths.local.txt ]] || lists+=(.github/lint/vendored-paths.local.txt)
awk 1 "${lists[@]}" >"${files}"
vendored=()
while IFS= read -r entry; do
  entry=${entry%$'\r'}
  case ${entry} in
    '') ;;
    /* | */) vendored+=("${entry}") ;;
    *) die "Invalid vendored path: ${entry}. Run Install-Lint again." ;;
  esac
done <"${files}"
workflows=() actions=() manifests=()
git ls-files --cached --others --exclude-standard -z >"${files}"
while IFS= read -r -d '' file; do
  [[ -f ${file} ]] || continue
  vendored_file=false
  for entry in "${vendored[@]}"; do
    case ${entry} in
      /*/) [[ ${file} != "${entry:1}"* ]] || vendored_file=true ;;
      /*) [[ ${file} != "${entry:1}" ]] || vendored_file=true ;;
      *) [[ /${file} != *"/${entry}"* ]] || vendored_file=true ;;
    esac
  done
  [[ ${vendored_file} == false ]] || continue
  case ${file} in
    .github/workflows/*.yml | .github/workflows/*.yaml) workflows+=("${file}") ;;
    action.yml | */action.yml | action.yaml | */action.yaml) actions+=("${file}") ;;
    Cargo.toml | */Cargo.toml) manifests+=("${file}") ;;
    *) ;;
  esac
done <"${files}"
for tool in typos gitleaks; do require_tool "${tool}"; done
typos --config .github/lint/typos.toml
((${#workflows[@]} == 0)) || require_tool actionlint
((${#workflows[@]} == 0)) || actionlint "${workflows[@]}"
if ((${#workflows[@]} + ${#actions[@]} > 0)); then
  require_tool zizmor
  zizmor --offline --strict-collection --config .github/zizmor.yml "${workflows[@]}" "${actions[@]}"
fi
leak_options=(--no-banner --redact --verbose --ignore-gitleaks-allow --gitleaks-ignore-path /dev/null)
{
  printf '[extend]\npath = ".github/lint/gitleaks.toml"\n\n[[allowlists]]\npaths = [\n'
  printf "  '''^\\\\.git/''',\n"
  {
    printf '%s\n' "${vendored[@]}"
    git -c core.quotepath=off ls-files --others --directory | sed 's#^#/#'
  } | sed -e 's/[][\\.*^$+?(){}|]/\\&/g' -e "s#^/\(.*/\)\$#  '''^\1''',#" \
    -e "s#^/\(.*\)\$#  '''^\1\$''',#" -e "s#^\([^ ].*\)\$#  '''(^|/)\1''',#"
  printf ']\n'
} >"${leak_config}"
gitleaks dir --config "${leak_config}" "${leak_options[@]}" .
if [[ ${CI:-false} != true ]]; then
  unpushed=$(git rev-list --branches --not --remotes -n 1)
  if [[ -n ${unpushed} ]]; then
    gitleaks git --config .github/lint/gitleaks.toml "${leak_options[@]}" --log-opts="--branches --not --remotes" .
  fi
fi
if [[ ${CI:-false} != true && -d .github/workflows ]] && command -v pwsh >/dev/null; then
  ws=workflow-syntax/Assert-WorkflowSyntax.ps1 cs=conformance/Assert-Conformance.ps1
  for d in "${WORKFLOWS_ROOT:-}" "${root}" "${root}/../workflows" "${root}/../../Tools/workflows" \
    "${root}/../Tools/workflows" "${root}/../../workflows"; do
    [[ -n ${d} && -f ${d}/${ws} && -f ${d}/${cs} ]] || continue
    pwsh -NoProfile -NonInteractive -File "${d}/${ws}" -Root "${root}"
    pwsh -NoProfile -NonInteractive -File "${d}/${cs}" -Root "${root}" -SharedRoot "${d}" -Pins off -LintBaseline fail
    break
  done
fi
declare -A checked=()
for manifest in "${manifests[@]}"; do
  for tool in cargo cargo-deny; do require_tool "${tool}"; done
  workspace=$(cargo locate-project --workspace --message-format plain --manifest-path "${manifest}")
  [[ -z ${checked[${workspace}]:-} ]] || continue
  checked[${workspace}]=1
  deny=(cargo deny --manifest-path "${workspace}" --workspace --config "${root}/.github/lint/deny.toml" check)
  "${deny[@]}" bans licenses sources
  if [[ ${CARGO_DENY_STRICT_ADVISORIES:-0} == 1 || ${GITHUB_EVENT_NAME:-} =~ ^(schedule|workflow_dispatch)$ ]]; then
    "${deny[@]}" advisories
  elif ! "${deny[@]}" advisories; then
    if [[ ${CI:-false} == true ]]; then
      printf '::warning::cargo-deny advisories check failed for %s\n' "${workspace}"
    else
      printf 'WARN: cargo-deny advisories check failed for %s\n' "${workspace}" >&2
    fi
  fi
done
