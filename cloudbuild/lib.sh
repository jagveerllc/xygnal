#!/usr/bin/env bash
# What the Cloud Build configs of every repository share. Source it in a step on the Cloud Build docker builder image
# (bash, curl, python3, docker); the functions marked "any image" need only bash:
#
#   . cloudbuild/lib.sh
#
# The configs pass the build's values in options.env: BUILD_ID, PROJECT_ID, LOCATION, COMMIT_SHA, TAG_NAME, REPO_NAME and
# the user substitutions (REGISTRY, CI_REPORTS, CONNECTION, TEST_COMMIT, TEST_TAG). A manual `gcloud builds submit` has no
# COMMIT_SHA or TAG_NAME: TEST_COMMIT and TEST_TAG stand in for them.
#
# This file is a copy: change it in the shared packages' repository (shared/), whose tools/repos.py keeps every copy the same.
set -euo pipefail

# Cloud Build steps share this directory. Tests supply their own.
CB_DIR=${CB_DIR:-/workspace/.cb}
mkdir -p -- "$CB_DIR/bin"
export PATH="$CB_DIR/bin:$PATH"

# Images for the functions and for cb_host_run. tools/repos.py keeps their digests at the ones every repository uses.
CB_SHELLCHECK_IMAGE=mirror.gcr.io/koalaman/shellcheck-alpine:v0.12.0@sha256:6c27438a73fe4eefccc8ec6043f212f3fa13c29d7588abc24338ecd11c4245dd
CB_GITLEAKS_IMAGE=mirror.gcr.io/zricethezav/gitleaks:v8.30.1@sha256:c00b6bd0aeb3071cbcb79009cb16a60dd9e0a7c60e2be9ab65d25e6bc8abbb7f
CB_PYTHON_IMAGE=mirror.gcr.io/library/python:3.13@sha256:c755b9da2bbf247d2ee0b9ea65436657f28b6e16fe086a8f5a3db99eea1d46de
CB_POSTGRES_IMAGE=mirror.gcr.io/library/postgres:17-alpine@sha256:84962f84a57fd2e6333de040999ad81cb6497e10bbf428579955fec06c5db325
CB_BUILDKIT_IMAGE=mirror.gcr.io/moby/buildkit:buildx-stable-1@sha256:806a47f64ca083ba5729962932a9a5221cce2caf09948e20e671161835091f0c
CB_SBOM_IMAGE=docker.io/docker/buildkit-syft-scanner:stable-1@sha256:a190379321cf51fba8c284a1834555b55e7bf58d577d574db23370461defc430
CB_DOCKER_IMAGE=gcr.io/cloud-builders/docker:20.10.24@sha256:437b6f5371dbf48293e0c5188fb2fe2a3ac2413359b643dcff6d24c099dc7dc6
# Only for the steps of a repository's own ci.yaml.
# shellcheck disable=SC2034
CB_PLAYWRIGHT_IMAGE=mcr.microsoft.com/playwright:v1.66.1-noble@sha256:6e51ecafc37cbc4a35e851b5610767561f89e7f0de7d2e91032b74a24f854199

# Tools, each with the checksum its release publishes for linux-amd64. Change both together.
CB_HELM_VERSION=v4.3.1
CB_HELM_SHA256=0403a88ae20913d11b10a2467b50087721fea7581736da6b9d3992f5357fe54b
CB_KUBECONFORM_VERSION=v0.8.0
CB_KUBECONFORM_SHA256=9bc2bffbf71f261128533edaf912153948b7ff238f9a531ae6d34466ec287883
CB_JQ_VERSION=1.8.1
CB_JQ_SHA256=020468de7539ce70ef1bceaf7cde2e8c4f2ca6c3afb84642aabc5c97d9fc2a0d

cb_log() { echo "cloudbuild: $*" >&2; }

# The commit being built (full SHA).
cb_commit() {
  local commit="${COMMIT_SHA:-${TEST_COMMIT:-}}"
  [[ "$commit" =~ ^[0-9a-f]{40}$ ]] || { cb_log "no commit SHA (set _TEST_COMMIT for a manual build)"; return 1; }
  echo "$commit"
}

cb_short() { local c; c=$(cb_commit) && echo "${c:0:7}"; }

# An access token for the build's service account, from the metadata server.
cb_token() {
  curl -fsS -H 'Metadata-Flavor: Google' \
    'http://metadata.google.internal/computeMetadata/v1/instance/service-accounts/default/token' |
    python3 -I -c 'import json, sys; print(json.load(sys.stdin)["access_token"])'
}

# A tool into $CB_DIR/bin, which is on PATH here and in cb_host_run's containers: cb_install helm kubeconform jq
cb_install() {
  local tool url sha256 tmp
  for tool in "$@"; do
    [[ ! -x "$CB_DIR/bin/$tool" ]] || continue
    case "$tool" in
      helm) url="https://get.helm.sh/helm-${CB_HELM_VERSION}-linux-amd64.tar.gz" sha256=$CB_HELM_SHA256 ;;
      kubeconform)
        url="https://github.com/yannh/kubeconform/releases/download/${CB_KUBECONFORM_VERSION}/kubeconform-linux-amd64.tar.gz"
        sha256=$CB_KUBECONFORM_SHA256
        ;;
      jq) url="https://github.com/jqlang/jq/releases/download/jq-${CB_JQ_VERSION}/jq-linux-amd64" sha256=$CB_JQ_SHA256 ;;
      *) cb_log "unknown tool $tool"; return 1 ;;
    esac
    tmp=$(mktemp -d "$CB_DIR/install.XXXXXXXX") || return 1
    curl -fsSL --retry 3 -o "$tmp/download" "$url" || return 1
    echo "$sha256  $tmp/download" | sha256sum --check --quiet || return 1
    if [[ "$url" == *.tar.gz ]]; then
      tar -xzf "$tmp/download" -C "$tmp" || return 1
      cp "$(find "$tmp" -name "$tool" -type f)" "$tmp/tool" || return 1
    else
      mv "$tmp/download" "$tmp/tool" || return 1
    fi
    chmod 755 "$tmp/tool"
    # A rename: another step may be running the tool.
    mv -f "$tmp/tool" "$CB_DIR/bin/$tool"
    rm -rf "$tmp"
    cb_log "installed $tool"
  done
}

# Puts this step's docker CLI and its compose plugin where cb_host_run's containers, and steps on other images, find them:
# $CB_DIR/bin and DOCKER_CONFIG=$CB_DIR/docker.
cb_share_docker_cli() {
  local plugin from to part
  [[ ! -x "$CB_DIR/bin/docker" ]] || return 0
  plugin=$(docker info --format '{{range .ClientInfo.Plugins}}{{if eq .Name "compose"}}{{.Path}}{{end}}{{end}}' 2>/dev/null) || plugin=""
  mkdir -p "$CB_DIR/docker/cli-plugins"
  for from in "$plugin" "$(command -v docker)"; do
    [[ -n "$from" ]] || continue
    to="$CB_DIR/bin/docker"
    if [[ "$from" == "$plugin" ]]; then to="$CB_DIR/docker/cli-plugins/docker-compose"; fi
    # A name of its own: every step is process 1 of its container, and two can be here at once.
    part=$(mktemp "$to.XXXXXXXX") && cp "$from" "$part" && chmod 755 "$part" && mv -f "$part" "$to" || return 1
  done
}

# Runs a command in a container on the build VM's host network, with this step's volumes (/workspace, the Docker socket).
# Containers started with `-p 127.0.0.1:<port>:...` are reachable there on 127.0.0.1; from the step itself they are not.
#   cb_host_run "$CB_PLAYWRIGHT_IMAGE" 'cd test/e2e && npm test'
cb_host_run() {
  local image=$1; shift
  cb_share_docker_cli || return 1
  docker run --rm --network host --volumes-from "$(hostname)" -w /workspace \
    -e PATH="$CB_DIR/bin:/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin" \
    -e DOCKER_CONFIG="$CB_DIR/docker" -e CI=true --entrypoint bash "$image" -c "$*"
}

# Runs a command of another image on this step's files: cb_run <image> <entrypoint> <arguments...>
cb_run() {
  local image=$1 entrypoint=$2; shift 2
  docker run --rm --volumes-from "$(hostname)" -w /workspace --entrypoint "$entrypoint" "$image" "$@"
}

# Starts a PostgreSQL for tests on the build's network and waits for it: cb_postgres [name]. The tests create their own
# databases, with Host=<name>;Port=5432;Username=postgres;Password=postgres.
cb_postgres() {
  local name=${1:-ci-postgres}
  docker run -d --name "$name" --network cloudbuild -e POSTGRES_PASSWORD=postgres \
    "$CB_POSTGRES_IMAGE" -c max_connections=300 >/dev/null || return 1
  for _ in $(seq 60); do
    # Over TCP: while the image prepares its first start, the server listens only on its socket.
    if docker exec "$name" pg_isready -q -h 127.0.0.1 -U postgres; then return 0; fi
    sleep 1
  done
  docker logs "$name"
  cb_log "$name did not start"
  return 1
}

# What a build changes in the compose project that the arguments (or COMPOSE_FILE) name. Prints a compose file to use as the last:
#   cb_compose_override -f compose.yaml > "$CB_DIR/compose.engine.yaml"
# Docker Hub's own images come from Google's mirror, because Docker Hub counts the pulls of a build machine's address. And
# compose refuses healthcheck.start_interval on a Docker Engine older than 25 (API 1.44), such as Cloud Build's.
cb_compose_override() {
  local api
  api=$(docker version --format '{{.Server.APIVersion}}') || return 1
  docker compose "$@" config --format json | python3 -I -c '
import json, sys
old = tuple(map(int, sys.argv[1].split("."))) < (1, 44)
changes = {}
for name, service in json.load(sys.stdin).get("services", {}).items():
    image, change = service.get("image", ""), {}
    if "@sha256:" in image and "/" not in image:
        change["image"] = "mirror.gcr.io/library/" + image
    if old and "start_interval" in (service.get("healthcheck") or {}):
        change["healthcheck"] = {"start_interval": "RESET"}
    if change:
        changes[name] = change
print(json.dumps({"services": changes}, indent=2).replace("\"RESET\"", "!reset null"))' "$api"
}

# Runs shellcheck on every script and yamllint on the Cloud Build configs.
cb_lint() {
  cb_run "$CB_SHELLCHECK_IMAGE" sh -ec \
    "find . -name '*.sh' -not -path '*/node_modules/*' -not -path './.cb/*' -exec shellcheck -x -P SCRIPTDIR {} +" || return 1
  # shellcheck disable=SC2016 # The container's shell expands it.
  cb_run "$CB_PYTHON_IMAGE" sh -ec '
    # With the hashes of PyPI. PyYAML: the files for this image on Intel and on ARM.
    cat > /tmp/requirements.txt <<EOF
    yamllint==1.38.0 --hash=sha256:fc394a5b3be980a4062607b8fdddc0843f4fa394152b6da21722f5d59013c220
    pathspec==1.1.1 --hash=sha256:a00ce642f577bf7f473932318056212bc4f8bfdf53128c78bbd5af0b9b20b189
    pyyaml==6.0.3 --hash=sha256:0f29edc409a6392443abf94b9cf89ce99889a1dd5376d94316ae5145dfedd5d6 --hash=sha256:ee2922902c45ae8ccada2c5b501ab86c36525b883eff4255313a253a3160861c
EOF
    python3 -I -m pip install --quiet --root-user-action=ignore --no-deps --only-binary=:all: --require-hashes -r /tmp/requirements.txt
    yamllint --strict -d "{extends: default, rules: {line-length: disable, document-start: disable, comments: disable,
      comments-indentation: disable}}" $(find . -path "*/cloudbuild/*.yaml" -not -path "*/node_modules/*")'
}

# No secrets in the commit being built or in any before it. The checkout is one commit deep, so the history comes from
# GitHub through the build project's connection; without one (CONNECTION is empty) only the checkout is scanned. Findings
# that were reviewed and are no secrets go to .gitleaks.toml.
cb_secrets() {
  local github commit history=$CB_DIR/history.git arguments=(--redact --no-banner)
  [[ ! -f .gitleaks.toml ]] || arguments+=(--config /workspace/.gitleaks.toml)
  if [[ -z "${CONNECTION:-}" ]]; then
    cb_run "$CB_GITLEAKS_IMAGE" gitleaks dir "${arguments[@]}" . || return 1
    return 0
  fi
  github=$(cb_github) || return 1
  # The login is in the environment of git alone: in no command line, file or log.
  GIT_CONFIG_VALUE_0="Authorization: Basic $(printf 'x-access-token:%s' "${github#*$'\n'}" | base64 -w0)" \
    docker run --rm --volumes-from "$(hostname)" -e GIT_CONFIG_COUNT=1 -e GIT_CONFIG_KEY_0=http.https://github.com/.extraHeader \
    -e GIT_CONFIG_VALUE_0 --entrypoint git "$CB_GITLEAKS_IMAGE" \
    clone --quiet --bare "https://github.com/${github%%$'\n'*}.git" "$history" || return 1
  commit=$(cb_commit) || return 1
  # A manual build's commit may not be pushed.
  if cb_run "$CB_GITLEAKS_IMAGE" git -C "$history" cat-file -e "$commit^{commit}" 2>/dev/null; then
    arguments+=(--log-opts "$commit")
  else
    cb_log "$commit isn't on GitHub: scanning main"
    arguments+=(--log-opts HEAD)
  fi
  cb_run "$CB_GITLEAKS_IMAGE" gitleaks git "${arguments[@]}" "$history"
}

# Every chart in charts/ with every ci/*-values.yaml (on top of ci/base.yaml where a chart has one): helm lint, the
# rendered manifests against Kubernetes' schemas, then what ci/template-assertions.sh expects of the chart.
cb_charts() {
  local chart name values base
  cb_install helm kubeconform || return 1
  for chart in charts/*/; do
    chart=${chart%/} name=$(basename "$chart") base=()
    [[ ! -f "$chart/ci/base.yaml" ]] || base=(--values "$chart/ci/base.yaml")
    for values in "$chart"/ci/*-values.yaml; do
      cb_log "$values"
      helm lint "$chart" --strict "${base[@]}" --values "$values" || return 1
      helm template "$name" "$chart" --namespace "$name" "${base[@]}" --values "$values" |
        kubeconform -strict -summary -kubernetes-version 1.33.0 -schema-location default -schema-location \
          'https://raw.githubusercontent.com/datreeio/CRDs-catalog/3eb90d47aba8d61919d4419dd38301536e32a94b/{{.Group}}/{{.ResourceKind}}_{{.ResourceAPIVersion}}.json' || return 1
    done
    bash "$chart/ci/template-assertions.sh" || return 1
  done
}

# CI always tests its own revision. A newer push stops the checks, and never becomes their result. Manual smoke builds
# cannot qualify a commit for release. Any image.
cb_ci_revision() {
  if [[ -n "${COMMIT_SHA:-${TEST_COMMIT:-}}" ]]; then cb_commit; else echo "manual:${BUILD_ID:?}"; fi
}

cb_begin_ci() {
  if [[ -e "$CB_DIR/skip" || -e "$CB_DIR/ci-revision" ]]; then
    cb_log "unexpected stale CI state"
    return 1
  fi
  cb_ci_revision > "$CB_DIR/ci-revision"
  cb_watch_main
}

# The checks of a commit that a newer push to main has replaced cost machine time for nothing: the newer build runs them too. A
# container beside the steps looks every minute and leaves a mark, at which cb_check fails the build. A failed lookup stops
# nothing, and neither does a manual build.
cb_watch_main() {
  [[ -n "${COMMIT_SHA:-}" ]] || return 0
  docker run --detach --network cloudbuild --volumes-from "$(hostname)" -w /workspace \
    -e COMMIT_SHA -e CONNECTION -e REPO_NAME -e CB_DIR="$CB_DIR" --entrypoint bash "$CB_DOCKER_IMAGE" -c \
    '. cloudbuild/lib.sh; until cb_on_main "$COMMIT_SHA" behind; do sleep 60; done; touch "$CB_DIR/superseded"' >/dev/null ||
    cb_log "no lookout for a newer push"
}

# Runs a check and records whether it passed, so later steps run and upload their reports even after a failure. The last
# step (cb_verify_ci) requires a receipt for each check it names. Any image.
#   cb_check <name> <command or function> [arguments...]
cb_check() {
  local name=$1 status=0 check; shift
  # In the background, so that a newer push can stop it. bash ignores `set -e` inside a condition, so a function would go on
  # after a failed command.
  (set -e; "$@") <&0 &
  check=$!
  while kill -0 "$check" 2>/dev/null; do
    if [[ -e "$CB_DIR/superseded" ]]; then
      cb_log "$name: stopped, a newer push to main has its own build"
      kill "$check" 2>/dev/null || true
      exit 1
    fi
    sleep 0.5
  done
  wait "$check" || status=$?
  if ((status == 0)); then
    cb_ci_revision > "$CB_DIR/passed-$name"
    cb_log "$name: ok"
  else
    cb_log "$name: FAILED"
    touch "$CB_DIR/failed-$name"
  fi
}

# Fails when a .NET test was skipped, from the .trx files in a folder. CI has everything the tests need, so a skipped one means
# that it was not found.   cb_no_skips <folder>
cb_no_skips() {
  local status=0
  grep -l 'outcome="NotExecuted"' "$1"/*.trx || status=$?
  ((status == 1)) || { cb_log "tests were skipped, or $1 has no results"; return 1; }
}

cb_failed() { [[ -f "$CB_DIR/failed-$1" ]]; }

cb_verify_ci() {
  local name marker revision failed=()
  revision=$(cb_ci_revision) || return 1
  if [[ -e "$CB_DIR/skip" || ! -s "$CB_DIR/ci-revision" || $(<"$CB_DIR/ci-revision") != "$revision" ]]; then
    cb_log "CI skipped or revision mismatch"
    return 1
  fi
  for marker in "$CB_DIR"/failed-*; do
    [[ ! -f "$marker" ]] || failed+=("${marker##*/failed-}")
  done
  for name in "$@"; do
    if [[ ! -s "$CB_DIR/passed-$name" || $(<"$CB_DIR/passed-$name") != "$revision" ]]; then
      failed+=("$name (no receipt for $revision)")
    fi
  done
  if ((${#failed[@]})); then cb_log "incomplete or failed: ${failed[*]}"; return 1; fi
  cb_log "required checks passed for $revision"
}

# owner/name of this repository and a read token for it, on two lines, from the build project's GitHub connection.
cb_github() {
  local token
  [[ -n "${CONNECTION:-}" && -n "${REPO_NAME:-}" ]] || { cb_log "CONNECTION and REPO_NAME are needed"; return 1; }
  token=$(cb_token) || return 1
  TOKEN="$token" python3 -I - <<'PY'
import json, os, re, urllib.request

def call(url, method="GET", body=None):
    request = urllib.request.Request(url, data=body, method=method, headers={
        "Authorization": "Bearer " + os.environ["TOKEN"], "Content-Type": "application/json"})
    with urllib.request.urlopen(request, timeout=30) as response:
        return json.load(response)

repository = "https://cloudbuild.googleapis.com/v2/{}/repositories/{}".format(os.environ["CONNECTION"], os.environ["REPO_NAME"])
print(re.sub(r"\.git$", "", call(repository)["remoteUri"].split("github.com/", 1)[1]))
print(call(repository + ":accessReadToken", "POST", b"{}")["token"])
PY
}

# Succeeds when the commit is on the repository's main branch: cb_on_main <commit> [identical|behind]
cb_on_main() {
  local commit=$1 expected=${2:-identical,behind} github status
  github=$(cb_github) || return 1
  status=$(GITHUB="$github" COMMIT="$commit" python3 -I - <<'PY'
import json, os, urllib.request
repository, token = os.environ["GITHUB"].split("\n")
request = urllib.request.Request("https://api.github.com/repos/{}/compare/main...{}".format(repository, os.environ["COMMIT"]),
                                 headers={"Authorization": "Bearer " + token, "Accept": "application/vnd.github+json"})
with urllib.request.urlopen(request, timeout=30) as response:
    print(json.load(response)["status"])
PY
  ) || return 1
  cb_log "${commit:0:7} against main: $status"
  [[ ",$expected," == *",$status,"* ]]
}

# Check direct tags too. Never accept a manual smoke build, another trigger
# or a legacy CI build without an explicit final verification step.
cb_require_ci() {
  local token
  token=$(cb_token) || return 1
  TOKEN="$token" COMMIT="$1" python3 -I - <<'PYTHON'
import json, os, urllib.parse, urllib.request


def fetch(url):
    request = urllib.request.Request(url, headers={"Authorization": "Bearer " + os.environ["TOKEN"]})
    with urllib.request.urlopen(request, timeout=30) as response:
        return json.load(response)


def checked_revision(fetch, base, trigger, sha):
    query = {"filter": f'trigger_id="{trigger}" AND status="SUCCESS"', "pageSize": 50}
    while True:
        page = fetch(base + "/builds?" + urllib.parse.urlencode(query))
        for build in page.get("builds", []):
            subs = build.get("substitutions", {})
            if (build.get("buildTriggerId") != trigger or build.get("status") != "SUCCESS"
                    or subs.get("COMMIT_SHA") != sha or subs.get("BRANCH_NAME") != "main"):
                continue
            steps = build.get("steps", [])
            if (steps and steps[-1].get("id") == "ci-verified"
                    and all(step.get("status") == "SUCCESS" for step in steps)):
                return build["id"]
        if not page.get("nextPageToken"):
            return None
        query["pageToken"] = page["nextPageToken"]


base = "https://cloudbuild.googleapis.com/v1/projects/{}/locations/{}".format(
    os.environ["PROJECT_ID"], os.environ["LOCATION"])
target = "ci-" + os.environ["REPO_NAME"]
url = base + "/triggers"
while True:
    page = fetch(url)
    trigger = next((it["id"] for it in page.get("triggers", []) if it["name"] == target), None)
    if trigger:
        break
    if not page.get("nextPageToken"):
        raise SystemExit("no CI trigger for " + target)
    url = base + "/triggers?" + urllib.parse.urlencode({"pageToken": page["nextPageToken"]})
proof = checked_revision(fetch, base, trigger, os.environ["COMMIT"])
if not proof:
    raise SystemExit("no verified main CI build for " + os.environ["COMMIT"])
print("cloudbuild: verified CI build " + proof)
PYTHON
}

# The release version from the tag (vX.Y.Z or vX.Y.Z-<pre-release>), or fails.
cb_release_version() {
  local tag="${TAG_NAME:-${TEST_TAG:-}}" version ident semver
  version="${tag#v}"
  ident='(0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)'
  semver="^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-${ident}(\.${ident})*)?$"
  if [[ "$tag" != v* || ! "$version" =~ $semver ]]; then
    cb_log "tag '$tag' is not vMAJOR.MINOR.PATCH or vMAJOR.MINOR.PATCH-PRERELEASE"
    return 1
  fi
  echo "$version"
}

# Docker credentials for the registry host in REGISTRY (Artifact Registry), as the build's service account.
cb_registry_login() {
  [[ -n "${REGISTRY:-}" ]] || { cb_log "REGISTRY is not set"; return 1; }
  cb_token | docker login -u oauth2accesstoken --password-stdin "https://${REGISTRY%%/*}" >/dev/null
}

# A BuildKit builder (docker-container driver) that pulls Docker Hub images through mirror.gcr.io.
cb_buildx_setup() {
  if docker buildx use cb 2>/dev/null; then return 0; fi
  cat > "$CB_DIR/buildkitd.toml" <<'TOML'
[registry."docker.io"]
  mirrors = ["mirror.gcr.io"]
TOML
  docker buildx create --name cb --driver docker-container \
    --driver-opt "image=${CB_BUILDKIT_IMAGE}" --config "$CB_DIR/buildkitd.toml" --use >/dev/null || return 1
  docker buildx inspect --bootstrap >/dev/null
}

# A tagged release never imports a mutable build cache. BuildKit publishes an OCI index with the runnable amd64 image, its
# provenance and its software bill of materials.
cb_release_flags() {
  echo --no-cache
  echo --provenance=mode=max
  echo "--sbom=generator=$CB_SBOM_IMAGE"
}

# Registry cache arguments for CI and main builds only. Only main updates the cache.
cb_cache_args() {
  local image=$1 write=${2:-0}
  [[ -n "${REGISTRY:-}" ]] || return 0
  echo "--cache-from=type=registry,ref=${REGISTRY}/cache/${image}"
  if [[ "$write" == 1 ]]; then
    echo "--cache-to=type=registry,ref=${REGISTRY}/cache/${image},mode=max,image-manifest=true,oci-mediatypes=true"
  fi
}

# The images this repository publishes, from cloudbuild/images.txt. A line has the image's name, its Dockerfile, the build
# context and, for a stage that isn't the Dockerfile's last, the stage.
cb_images() { awk '!/^ *(#|$)/' cloudbuild/images.txt; }

# Builds all of them for linux/amd64 at the same time. The Dockerfiles label the images from VERSION and REVISION.
#   cb_build_images load                    <name>:local in the build's Docker, for compose files and tests
#   cb_build_images push <version> <tag>    $REGISTRY/images/<name>:<tag>, and writes the registry cache
#   cb_build_images release <version>       $REGISTRY/images/<name>:<version>, attested, without a cache
cb_build_images() {
  local mode=$1 version=${2:-0.0.0-ci} tag=${3:-${2:-}} commit name file context stage i arguments flags
  local names=() builds=() failed=()
  commit=$(cb_commit 2>/dev/null) || commit=""
  if [[ "$mode" != load || -n "${REGISTRY:-}" ]]; then cb_registry_login || return 1; fi
  cb_buildx_setup || return 1
  while read -r name file context stage; do
    arguments=(--platform linux/amd64 --progress plain --secret "id=npmrc,src=${HOME}/.npmrc" -f "$file"
      --build-arg "VERSION=$version" --build-arg "REVISION=$commit" ${stage:+--target "$stage"})
    case "$mode" in
      load) arguments+=(--load -t "$name:local"); mapfile -t flags < <(cb_cache_args "$name") ;;
      push) arguments+=(--push -t "$REGISTRY/images/$name:$tag"); mapfile -t flags < <(cb_cache_args "$name" 1) ;;
      release) arguments+=(--push -t "$REGISTRY/images/$name:$version"); mapfile -t flags < <(cb_release_flags) ;;
      *) cb_log "cb_build_images load | push <version> <tag> | release <version>"; return 2 ;;
    esac
    (
      [[ "$mode" == release ]] || export BUILDX_NO_DEFAULT_ATTESTATIONS=1
      docker buildx build "${arguments[@]}" "${flags[@]}" "$context" </dev/null 2>&1 | sed -u "s/^/[$name] /"
    ) &
    names+=("$name") builds+=("$!")
  done < <(cb_images)
  ((${#names[@]})) || { cb_log "cloudbuild/images.txt names no image"; return 1; }
  for i in "${!names[@]}"; do wait "${builds[$i]}" || failed+=("${names[$i]}"); done
  if ((${#failed[@]})); then cb_log "not built: ${failed[*]}"; return 1; fi
  cb_log "built ${names[*]} ($mode, version $version)"
}

# Only staging publication can be superseded. A failed lookup still builds the commit's own images.
cb_skip_if_superseded() {
  if [[ -n "${COMMIT_SHA:-}" ]] && cb_on_main "$COMMIT_SHA" behind; then
    cb_log "stale staging revision"
    touch "$CB_DIR/skip"
  fi
}

cb_skipped() { [[ -f "$CB_DIR/skip" ]]; }

# A floating main tag needs a confirmed head.
cb_main_head() {
  [[ -n "${COMMIT_SHA:-}" ]] && cb_on_main "$COMMIT_SHA" identical
}

# publish.yaml: the images of a push to main, as sha-<7>. Not the bare short SHA: one that is all digits with a leading
# zero is no SemVer.
cb_publish_images() {
  local short
  cb_skip_if_superseded
  if cb_skipped; then return 0; fi
  short=$(cb_short) || return 1
  python3 -I cloudbuild/packages.py || return 1
  cb_build_images push "0.0.0-main.sha-$short" "sha-$short"
}

# Builds can finish out of order: only one that no newer push has superseded moves main, on all images together.
cb_publish_main_tag() {
  local short name
  if cb_skipped || ! cb_main_head; then return 0; fi
  short=$(cb_short) || return 1
  cb_registry_login || return 1
  while read -r name _; do
    docker buildx imagetools create --prefer-index=false --tag "$REGISTRY/images/$name:main" "$REGISTRY/images/$name:sha-$short" \
      </dev/null || return 1
  done < <(cb_images)
  cb_log "main is sha-$short"
}

# release.yaml, before anything is built: a SemVer tag on a commit of main that CI has verified, and a version that nobody
# has published or is publishing.
cb_release_begin() {
  local version commit
  version=$(cb_release_version) || return 1
  commit=$(cb_commit) || return 1
  cb_on_main "$commit" || { cb_log "release tags must point to a commit on main"; return 1; }
  cb_require_ci "$commit" || return 1
  cb_aliases --preflight "$version" || return 1
  cb_log "releasing $version from ${commit:0:7}"
}

cb_aliases() {
  local token images
  token=$(cb_token) || return 1
  images=$(cb_images | awk '{print $1}' | tr '\n' ' ') || return 1
  TOKEN="$token" RELEASE_IMAGES="$images" python3 -I cloudbuild/release-aliases.py "$@"
}

cb_release_images() {
  local version
  version=$(cb_release_version) || return 1
  python3 -I cloudbuild/packages.py || return 1
  cb_build_images release "$version"
}

# After the images, so that a published chart never names an image that isn't there.
cb_release_charts() {
  local version chart
  [[ -d charts ]] || return 0
  version=$(cb_release_version) || return 1
  cb_install helm || return 1
  cb_token | helm registry login "${REGISTRY%%/*}" --username oauth2accesstoken --password-stdin || return 1
  for chart in charts/*/; do
    chart=$(basename "$chart")
    helm package "charts/$chart" --version "$version" --app-version "$version" --destination "$CB_DIR/charts" || return 1
    helm push "$CB_DIR/charts/$chart-$version.tgz" "oci://$REGISTRY/charts" || return 1
  done
}

# Last, when every artifact is there: a final version moves X.Y and latest.
cb_release_aliases() {
  local version
  version=$(cb_release_version) || return 1
  cb_aliases "$version"
}

# Uploads a directory of reports to CI_REPORTS (gs://<bucket>/<repo>) under <build id>/<dir>,
# whatever the checks found. Only creates objects (the build's service account can't read the bucket).
#   cb_upload_reports <dir>
cb_upload_reports() {
  local dir=$1 token
  [[ -n "${CI_REPORTS:-}" && -d "$dir" ]] || return 0
  token=$(cb_token)
  TOKEN="$token" DIR="$dir" python3 -I - <<'PY'
import mimetypes, os, sys, urllib.parse, urllib.request

target = os.environ["CI_REPORTS"]
target = target[5:] if target.startswith("gs://") else target
bucket, _, prefix = target.partition("/")
root = os.environ["DIR"].rstrip("/")
count = 0
for folder, _, files in os.walk(root):
    for name in files:
        path = os.path.join(folder, name)
        key = "/".join(p for p in (prefix, os.environ["BUILD_ID"], path) if p)
        url = "https://storage.googleapis.com/upload/storage/v1/b/{}/o?uploadType=media&name={}".format(
            bucket, urllib.parse.quote(key, safe=""))
        with open(path, "rb") as f:
            request = urllib.request.Request(url, data=f.read(), method="POST", headers={
                "Authorization": "Bearer " + os.environ["TOKEN"],
                "Content-Type": mimetypes.guess_type(name)[0] or "application/octet-stream"})
        urllib.request.urlopen(request, timeout=60).close()
        count += 1
print("cloudbuild: uploaded {} report files to gs://{}/{}/{}/{}".format(
    count, bucket, prefix, os.environ["BUILD_ID"], root), file=sys.stderr)
PY
}
