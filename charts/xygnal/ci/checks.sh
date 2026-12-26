#!/usr/bin/env bash
# This file is a copy: change it in the shared packages' repository (shared/), whose tools/repos.py keeps every copy the same.
# What the charts of all apps must do. ci/template-assertions.sh sources it, adds what is the app's own, and ends with
# `finish`. It renders with `helm template` and looks at the manifests, or at the error for values that the chart must refuse.
# Needs only helm, awk and grep.
set -euo pipefail

ci="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
chart="${ci%/*}"
app="${chart##*/}"
failures=0

ok() { printf 'ok    %s\n' "$1"; }
not_ok() {
  printf 'FAIL  %s\n' "$1"
  failures=$((failures + 1))
}
finish() {
  if ((failures > 0)); then
    echo "$failures assertion(s) failed"
    exit 1
  fi
  echo "All assertions passed"
}

# Release "t" in namespace "ns". base.yaml has what every install says; later values add to it.
render() { helm template t "$chart" --namespace ns -f "$ci/base.yaml" "$@"; }
# The same, but a failure prints nothing, and the assertions on it fail.
rendered() { render "$@" 2>/dev/null || true; }
# What an install tells the person who ran it.
notes() { helm install t "$chart" --namespace ns --dry-run=client -f "$ci/base.yaml" "$@" 2>&1 | sed -n '/^NOTES:/,$p' || true; }

# The document of this kind and name.   doc KIND NAME <<<"$manifests"
doc() {
  awk -v kind="$1" -v name="$2" '
    function flush() { gsub(/["\047]/, "", n); if (k == kind && n == name) printf "%s", buf; buf = ""; k = ""; n = ""; meta = 0 }
    /^---/ { flush(); next }
    { buf = buf $0 "\n" }
    /^kind: / { k = $2 }
    /^metadata:/ { meta = 1; next }
    meta && /^  name: / && n == "" { n = $2 }
    /^[^ #]/ { meta = 0 }
    END { flush() }'
}
# A Deployment or a NetworkPolicy.   deployment backend HELM-ARGS...
deployment() { rendered "${@:2}" | doc Deployment "t-$app-$1"; }
policy() { rendered --set networkPolicy.enabled=true "${@:2}" | doc NetworkPolicy "t-$app-$1"; }
# A variable of a Deployment, with its value or its Secret's key.   variable backend Accounts__Url HELM-ARGS...
variable() { deployment "$1" "${@:3}" | grep -A5 -- "- name: $2$" | awk 'NR > 1 && /- name: / { exit } { print }' || true; }
setting() { variable backend "$@"; }

# expect_has DESCRIPTION TEXT NEEDLE...: every needle is in the text.
expect_has() {
  local description=$1 text=$2 needle
  for needle in "${@:3}"; do
    if ! grep -qF -- "$needle" <<<"$text"; then
      not_ok "$description (missing: $needle)"
      return
    fi
  done
  ok "$description"
}
# expect_lacks DESCRIPTION TEXT NEEDLE...: no needle is in the text, which isn't empty.
expect_lacks() {
  local description=$1 text=$2 needle
  if [[ -z "$text" ]]; then
    not_ok "$description (nothing rendered)"
    return
  fi
  for needle in "${@:3}"; do
    if grep -qF -- "$needle" <<<"$text"; then
      not_ok "$description (unexpected: $needle)"
      return
    fi
  done
  ok "$description"
}
# expect_same DESCRIPTION EXPECTED ACTUAL
expect_same() {
  if [[ "$2" == "$3" ]]; then ok "$1"; else not_ok "$1 (expected: $2; got: $3)"; fi
}
# expect_refused DESCRIPTION MESSAGE HELM-ARGS...: rendering fails with this message.
expect_refused() {
  local description=$1 message=$2 output
  if output=$(render "${@:3}" 2>&1); then
    not_ok "$description (rendered without an error)"
  elif grep -qF -- "$message" <<<"$output"; then
    ok "$description"
  else
    not_ok "$description (the error doesn't say: $message)"
    tail -5 <<<"$output" | sed 's/^/      /'
  fi
}
# expect_secret KEY SETTING HELM-ARGS...: with these values the app needs this key of the Secret.
expect_secret() {
  local key=$1 setting=$2 value
  value=$(awk -F- '{ printf "%s", $1; for (i = 2; i <= NF; i++) printf "%s", toupper(substr($i, 1, 1)) substr($i, 2) }' <<<"$key")
  expect_refused "$key is needed" "needs secrets.$value" "${@:3}"
  expect_has "...and required" "$(setting "$setting" "${@:3}" --set "secrets.$value=placeholder-that-is-long-enough")" "name: t-$app" "key: $key" "optional: false"
  expect_has "...also in a Secret of your own" "$(notes --set secrets.existingSecret=mine "${@:3}")" 'existing Secret "mine"' "- $key"
}

default=$(render)
hosted=$(render -f "$ci/hosted-values.yaml")
ingress=$(render -f "$ci/ingress-values.yaml")
api=$(doc Deployment "t-$app-backend" <<<"$default")
web=$(doc Deployment "t-$app-frontend" <<<"$default")
job=$(doc Job "t-$app-migrate" <<<"$hosted")

echo "# The settings that every app has (docs/shared-settings.md)"

expect_refused "sign-in needs its address" "/config/accounts/issuer" --set config.accounts.issuer=
expect_has "...which the API knows" "$api" "name: Accounts__Issuer" 'value: "https://login.example.org/realms/example"'
if [[ $app != accounts ]]; then
  for key in url apiUrl; do
    expect_refused "Accounts needs its $key" "/config/accounts/$key" --set "config.accounts.$key="
  done
  expect_secret accounts-client-secret Accounts__ClientSecret --set secrets.accountsClientSecret=
  expect_has "the API knows Accounts" "$api" "name: Accounts__Url" 'value: "https://account.example.org"' "name: Accounts__ApiUrl"
fi
# shellcheck disable=SC2016 # Kubernetes would expand it, not this shell.
settings=$(deployment backend --set-json 'config.instance={"name":"For $(HOME)","supportedLocales":["en","de"]}' \
  --set-json 'config.navigation={"showPoweredBy":false,"customLinks":[{"label":"Help","url":"/help"}]}' \
  --set config.forwardedHeaders.forwardLimit=120,config.links.support=mailto:help@example.org)
# shellcheck disable=SC2016
expect_has "sections, lists, false and numbers become variables, and Kubernetes expands nothing in them" "$settings" \
  'value: "For $$(HOME)"' "name: Instance__SupportedLocales__1" "name: Navigation__ShowPoweredBy" 'value: "false"' "name: ForwardedHeaders__ForwardLimit" \
  'value: "120"' "name: Navigation__CustomLinks__0__Url" "name: Links__Support"
expect_lacks "what isn't set is left to the app" "$api" Branding__ Links__ RateLimits__ Commerce__
expect_refused "a setting has one place" "config.extraAppSettings.Features: set it in config instead" --set config.extraAppSettings.Features.Mcp=false
expect_refused "...so extraEnv isn't another" "backend.extraEnv.Accounts__Url: set it in config instead" \
  --set 'backend.extraEnv[0].name=Accounts__Url,backend.extraEnv[0].value=x'
expect_has "extraAppSettings are the app's last settings file" \
  "$(rendered --set config.extraAppSettings.Logging.LogLevel.Default=Debug | doc ConfigMap "t-$app")" '"Default": "Debug"'
for key in unknown=x config.unknown=x config.auth.mode=none config.features.unknown=true config.accounts.unknown=x secrets.unknown=x; do
  expect_refused "${key%=*} is refused" "additional properties" --set "$key"
done
expect_has "proxies in front are trusted by their addresses" "$(doc Deployment "t-$app-backend" <<<"$hosted")" \
  "name: ForwardedHeaders__KnownNetworks__2" 'value: "203.0.113.10/32"' "name: ForwardedHeaders__ForwardLimit" 'value: "2"'
expect_has "the app is at the forwarded port" "$(setting App__PublicUrl)" 'value: "http://localhost:8080"'
expect_has "...or at the host of its route" "$(setting App__PublicUrl -f "$ci/hosted-values.yaml")" "value: \"https://$app.example.org\""
expect_has "...or where you say" "$(setting App__PublicUrl --set config.publicUrl=https://a.example.org/)" 'value: "https://a.example.org'
expect_has "...or of its Ingress" "$(setting App__PublicUrl -f "$ci/ingress-values.yaml")" "value: \"https://$app.example.org\""

if [[ -n "$(setting Ai__Provider)" ]]; then
  echo "# The AI model"
  expect_has "there is none by default" "$(setting Ai__Provider)" 'value: "none"'
  expect_secret ai-api-key Ai__ApiKey --set config.ai.provider=gemini
  expect_secret ai-api-key Ai__ApiKey --set config.ai.provider=anthropic,config.ai.model=m
  expect_refused "vertex needs a project" "projectId" --set config.ai.provider=vertex
  expect_has "...and no key, as the pods' own identity asks it" "$(setting Ai__ApiKey --set config.ai.provider=vertex,config.ai.projectId=p)" "optional: true"
  expect_refused "openai needs an address" "baseUrl" --set config.ai.provider=openai,config.ai.model=m
  expect_refused "...and a model" "model" --set config.ai.provider=openai,config.ai.baseUrl=http://ollama:11434/v1
  expect_refused "an unknown provider is refused" "/config/ai/provider" --set config.ai.provider=other
  model='{"id":"m","name":"Model","thinkingLevel":"low","outputMultiplier":13.3334}'
  models=$(deployment backend --set config.ai.provider=openai,config.ai.baseUrl=http://ollama:11434/v1,config.ai.model=m --set-json "config.ai.models=[$model]")
  expect_has "the models people choose from come with their weights" "$models" "name: Ai__Models__0__Id" "name: Ai__Models__0__Name" \
    "name: Ai__Models__0__ThinkingLevel" "name: Ai__Models__0__OutputMultiplier" 'value: "13.3334"'
  expect_lacks "...the unset ones left to the app" "$models" "Ai__Models__0__UsageMultiplier"
  expect_refused "a weight is above 0" "/config/ai/models/0/usageMultiplier" --set-json 'config.ai.models=[{"id":"m","usageMultiplier":0}]'
  expect_refused "a model has no other settings" "additional properties 'price'" --set-json 'config.ai.models=[{"id":"m","price":1}]'
fi

echo "# Secrets"

secret=$(doc Secret "t-$app" <<<"$default")
# Every required key that the pods read from the release's Secret, and what the Secret has.
wanted=$(awk '/secretKeyRef:/ { name = key = "" } /^ +name: / { name = $2 } /^ +key: / { key = $2 } /optional: false/ { if (name == "t-'"$app"'") print key }' <<<"$default" | sort -u)
missing=""
for key in $wanted; do grep -q "^  $key: \".\+\"" <<<"$secret" || missing+=" $key"; done
expect_same "the chart's Secret has every key that the pods need" "" "$missing"
expect_lacks "...and none without a value" "$secret" ': ""'
expect_lacks "a Secret of your own replaces it" "$(rendered --set secrets.existingSecret=mine)" "kind: Secret"
if grep -q "key: signing-secret" <<<"$api"; then
  expect_refused "a short signing secret is refused" "/secrets/signingSecret" --set secrets.signingSecret=short
  given=0123456789abcdefghijklmnopqrstuvwxyz before=previous-signing-secret-0
  signing=$(rendered --set "secrets.signingSecret=$given,secrets.previousSigningSecrets={$given}" | doc Secret "t-$app")
  expect_has "one that you set is used as it is, like the ones from before" "$signing" \
    "  signing-secret: \"$(printf %s "$given" | base64)\"" "$before: \"$(printf %s "$given" | base64)\""
  expect_has "...which the pods read while they are there" "$(setting App__PreviousSigningSecrets__0)" "key: $before" "optional: true"
fi

echo "# The database"

expect_same "the API sets up the bundled database as it starts" "" "$(doc Job "t-$app-migrate" <<<"$default")"
expect_has "...once it answers" "$api" "name: wait-for-database" "name: Database__Migrate" 'value: "startup"'
expect_has "a Job sets up a database of your own before each release" "$job" "helm.sh/hook: pre-install,pre-upgrade" \
  "name: Database__Migrate" 'value: "only"' 'value: "postgres.example.internal"' "name: $app-db" "key: password" "name: Database__SslMode" 'value: "Require"' "name: Database__MaxPoolSize" 'value: "4"'
expect_lacks "...with the database's settings alone" "$job" Accounts__ App__ Ai__ Instance__ "name: $app-secrets" extra-env Logging__
expect_has "...as itself" "$job" "serviceAccountName: $app-migrate-staging"
expect_lacks "...without the app's identity" "$(doc ServiceAccount "$app-migrate-staging" <<<"$hosted")" workload-identity
expect_has "which the app's own has" "$(doc ServiceAccount "$app-staging" <<<"$hosted")" "example.org/workload-identity: $app"
expect_has "the web app has none, also after a version that gave it one" "$web" 'serviceAccountName: ""' 'serviceAccount: ""'
expect_has "the API then only checks" "$(setting Database__Migrate -f "$ci/hosted-values.yaml")" 'value: "skip"'
expect_same "database.migrate=skip leaves the setup to you" "" "$(rendered -f "$ci/hosted-values.yaml" --set database.migrate=skip | doc Job "t-$app-migrate")"
expect_refused "a Job can't come before the bundled database" "needs an external database" --set database.migrate=job
expect_refused "the Job's ServiceAccount isn't the app's" "must differ from serviceAccount.name" -f "$ci/hosted-values.yaml" \
  --set "database.migrationJob.serviceAccount.name=$app-staging"
existing=$(rendered -f "$ci/hosted-values.yaml" --set serviceAccount.create=false,database.migrationJob.serviceAccount.name=)
expect_same "with an account of your own the Job uses it too" "serviceAccountName: $app-staging" "$(doc Job "t-$app-migrate" <<<"$existing" | awk '/serviceAccountName/ { print $1, $2 }')"
expect_refused "a database of your own needs a host" "externalDatabase.host" --set postgresql.enabled=false,secrets.databasePassword=p
expect_refused "...and a password" "needs a password" --set postgresql.enabled=false,externalDatabase.host=db
own=$(rendered --set postgresql.enabled=false,externalDatabase.host=db,secrets.databasePassword=p | doc Secret "t-$app-migrate")
expect_same "the Job has a Secret of its own, with the password alone" "database-password" "$(awk '/^data:/ { data = 1; next } data { sub(":", "", $1); print $1 }' <<<"$own")"
expect_refused "a pool has connections" "maxPoolSize" --set externalDatabase.maxPoolSize=0

echo "# Pods"

# Every container of every manifest, by what it must and mustn't have.
for manifests in "$default" "$hosted" "$ingress"; do
  containers=$(grep -cE '^ +(- )?image: ' <<<"$manifests")
  expect_same "no container gains rights or writes to its image" "$containers $containers" \
    "$(grep -c 'allowPrivilegeEscalation: false' <<<"$manifests") $(grep -c 'readOnlyRootFilesystem: true' <<<"$manifests")"
  expect_same "images are the registry's or pinned by digest" "" \
    "$(awk '/^ +(- )?image: / { print $NF }' <<<"$manifests" | tr -d '"' | grep -vE '^registry\.example\.org/|@sha256:[0-9a-f]{64}$' || true)"
done
for part in backend frontend; do
  expect_has "the $part gets no Kubernetes token" "$(deployment "$part")" "automountServiceAccountToken: false"
  expect_has "a new $part pod is ready for a while before an old one stops" "$(deployment "$part")" \
    "minReadySeconds: 30" "maxUnavailable: 0" "preStop:" "seconds: 60"
  grace=$(deployment "$part" | awk '/terminationGracePeriodSeconds/ { print $2 }')
  if ((grace > 60)); then ok "...which has time to finish"; else not_ok "...which has time to finish ($grace)"; fi
  expect_refused "...always" "$part.terminationGracePeriodSeconds must be longer" --set "$part.terminationGracePeriodSeconds=60"
  expect_lacks "Kubernetes before 1.30 can't wait" "$(deployment "$part" --kube-version 1.29.0)" "preStop:"
  pin=sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef
  expect_has "the $part's image can be pinned" "$(deployment "$part" --set "$part.image.digest=$pin")" "image: registry.example.org/$app-$part@$pin"
  expect_refused "...by a whole digest" "/$part/image/digest" --set "$part.image.digest=sha256:abc"
  expect_has "...and spread by a disruption budget" "$(doc PodDisruptionBudget "t-$app-$part" <<<"$ingress")" "app.kubernetes.io/component: $part"
done
expect_refused "images need a registry" "global.imageRegistry is required" --set global.imageRegistry=
expect_refused "registry must not include a URL scheme" "imageRegistry" --set global.imageRegistry=https://registry.example.org
expect_has "registry accepts a trailing slash" "$(deployment backend --set global.imageRegistry=registry.example.org/team/)" "image: registry.example.org/team/$app-backend:"
expect_has "...or a place of their own" "$(deployment backend --set backend.image.repository=example.net/b)" "image: example.net/b:"
expect_has "they can have a folder and a tag" "$(deployment frontend --set image.repositoryPrefix=team/images,image.tag=main)" \
  "image: registry.example.org/team/images/$app-frontend:main"
expect_has "extra environment reaches the API" "$(doc Deployment "t-$app-backend" <<<"$hosted")" "name: Logging__LogLevel__Default" "t-extra-env"
expect_has "...and so do objects of your own" "$(doc ConfigMap t-extra-env <<<"$hosted")" "EXTRA: rendered with tpl"

worker=$(doc Deployment "t-$app-worker" <<<"$default")
if [[ -n "$worker" ]]; then
  # The names of a Deployment's variables, but for the two that say what it is.
  names() { awk '/^ +env:/ { env = 1; next } /^ +[a-zA-Z]+:/ && !/^ +(name|value|valueFrom|secretKeyRef|key|optional):/ { env = 0 } env && /- name: / { print $3 }' | grep -vE '^(App__Role|Database__Migrate)$'; }
  expect_same "the worker has the API's settings" "$(names <<<"$api")" "$(names <<<"$worker")"
  expect_has "...starts once the API has set up the database" "$worker" "name: wait-for-api"
  expect_lacks "...and takes no requests, so it needn't wait to stop" "$worker" "preStop:" "minReadySeconds:"
  expect_refused "...its extraEnv isn't another place for a setting either" "worker.extraEnv.Accounts__Url: set it in config instead" \
    --set 'worker.extraEnv[0].name=Accounts__Url,worker.extraEnv[0].value=x'
fi

echo "# Routes"

# "path type service" of every rule, sorted.
paths() {
  awk '
    /^ +- path: / { path = $NF } /^ +pathType: / { type = $NF; n++; paths[n] = path; types[n] = type }
    /^ +type: / { type = $NF } /^ +value: / { n++; paths[n] = $NF; types[n] = type }
    /^ +(- )?name: t-/ {
      sub(/^t-[a-z]*-/, "", $NF)
      for (i = 1; i <= n; i++) print paths[i], (types[i] == "Exact" ? "exact" : "prefix"), $NF
      n = 0
    }' | sort -u
}
via_ingress=$(doc Ingress "t-$app" <<<"$ingress" | paths)
expect_same "an Ingress and a Gateway send the same paths to the same places" "$via_ingress" "$(doc HTTPRoute "t-$app" <<<"$hosted" | paths)"
expect_has "the API is the backend, and the rest the web app" "$via_ingress" "/api prefix backend" "/ prefix frontend"
[[ $app == accounts ]] || expect_has "...but for assistants and their sign-in" "$via_ingress" "/mcp exact backend" \
  "/.well-known/oauth-protected-resource prefix backend"
expect_lacks "health checks are nobody else's" "$(doc Ingress "t-$app" <<<"$ingress")$(doc HTTPRoute "t-$app" <<<"$hosted")" /health
expect_refused "an app has one entrance" "Enable either ingress or httpRoute" -f "$ci/ingress-values.yaml" -f "$ci/hosted-values.yaml"
expect_refused "a route needs its Gateway" "httpRoute" --set "httpRoute.enabled=true,httpRoute.hostnames={$app.example.org}"
expect_has "without either the web app passes requests on" "$(variable frontend API_UPSTREAM)" "value: \"http://t-$app-backend.ns.svc.cluster.local:8080\""
expect_has "...and with one it doesn't" "$(variable frontend API_UPSTREAM -f "$ci/ingress-values.yaml")" 'value: ""'
expect_has "browsers may reach sign-in" "$(variable frontend CSP_CONNECT_SRC)" '"https://login.example.org'
expect_has "...and what you add" "$(variable frontend CSP_CONNECT_SRC --set 'frontend.csp.connectSrc={https://a.example.org}')" ' https://a.example.org"'
if grep -q "^    imgSrc: " "$chart/values.yaml"; then
  expect_has "...and get pictures from where you say" "$(variable frontend CSP_IMG_SRC --set 'frontend.csp.imgSrc={https://a.example.org}')" '"https://a.example.org"'
fi
expect_lacks "the web app knows no secret" "$web" secretKeyRef Accounts__

echo "# Network policies"

expect_has "the server may reach what you add" "$(policy backend-egress -f "$ci/hosted-values.yaml")" "kubernetes.io/metadata.name: accounts"
expect_has "...and the internet, but never the cloud's credentials" "$(policy backend-egress -f "$ci/hosted-values.yaml")" \
  "cidr: 0.0.0.0/0" "- 169.254.0.0/16" "- 168.63.129.16/32" "- 100.100.100.200/32" "- fe80::/10" "- fd00:ec2::254/128" "- fd20:ce::254/128"
expect_lacks "...only if you allow it" "$(policy backend-egress --set networkPolicy.allowExternalEgress=false)" ipBlock
for part in backend-ingress frontend; do
  expect_has "$part is open to the proxies in front" "$(doc NetworkPolicy "t-$app-$part" <<<"$ingress")" "kubernetes.io/metadata.name: ingress-nginx" "port: 8080"
done
# Accounts' API is there for the apps, wherever they are.
[[ $app == accounts ]] || expect_has "...and without one, only the web app and the release itself ask the API" "$(policy backend-ingress)" \
  "from:" "component: frontend" "component: worker" "component: test"
expect_lacks "the web app reaches nothing outside" "$(policy frontend)" ipBlock "port: 443" "component: postgresql"
expect_has "only the server reaches the bundled database" "$(policy postgresql)" "- backend" "- migrate" "port: 5432"
expect_lacks "...which reaches nothing" "$(policy postgresql)" "egress:" "component: frontend" ipBlock
