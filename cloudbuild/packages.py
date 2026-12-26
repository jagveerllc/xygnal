#!/usr/bin/env python3
"""Get the shared Jagveer packages this checkout locks from their private registry.

  python3 -I cloudbuild/packages.py [CHECKOUT...]

The lock files name exact versions and hashes, but no registry. For each checkout (default: this one) this
  - lets npm install @jagveer/*: the scope's registry and a login that lasts an hour go to ~/.npmrc,
  - downloads the Jagveer.Platform.*.nupkg files its packages.lock.json files name into backend/vendor, the
    folder NuGet restores them from, and checks each one against its contentHash.
Run it before npm ci, dotnet restore or an image build. Image builds take the login as the build secret npmrc:
docker build --secret id=npmrc,src=$HOME/.npmrc, or NPMRC=$HOME/.npmrc docker compose build.

Settings come from the environment or from ~/.config/jagveer/packages.env (NAME=value lines):
  NPM_REGISTRY      the npm registry's URL, ending in a slash
  NUGET_REPOSITORY  the Artifact Registry repository with the .nupkg files:
                    projects/<project>/locations/<location>/repositories/<repository>
  PACKAGE_READER    optional: the service account to act as, for a caller whose own login npm can't use

The caller is the build's service account on Google Cloud, otherwise gcloud's account.

This file is a copy: change it in the shared packages' repository (shared/), whose
tools/repos.py keeps every copy the same.
"""
import base64
import hashlib
import json
import os
import pathlib
import re
import subprocess
import sys
import urllib.error
import urllib.parse
import urllib.request

SETTINGS = pathlib.Path.home() / ".config/jagveer/packages.env"
SKIP = {".git", "node_modules", "bin", "obj", "dist", "artifacts"}


def fail(message):
    sys.exit("packages: " + message)


def settings():
    values = {}
    if SETTINGS.is_file():
        for line in SETTINGS.read_text().splitlines():
            name, separator, value = line.partition("=")
            if separator and not line.lstrip().startswith("#"):
                values[name.strip()] = value.strip()
    # A build sets these to empty values when it has no registry.
    values.update({name: os.environ[name] for name in ("NPM_REGISTRY", "NUGET_REPOSITORY", "PACKAGE_READER")
                   if os.environ.get(name)})
    npm, nuget = values.get("NPM_REGISTRY", ""), values.get("NUGET_REPOSITORY", "")
    if not npm or not nuget:
        fail("the shared packages (@jagveer/*, Jagveer.Platform.*) are in a private registry for now. Set NPM_REGISTRY "
             f"and NUGET_REPOSITORY in the environment or in {SETTINGS} (see the top of this file).")
    if not re.fullmatch(r"https://[\w.:-]+/(?:[\w.-]+/)*", npm):
        fail("NPM_REGISTRY must be an https URL that ends in a slash")
    if not re.fullmatch(r"projects/[\w.:-]+/locations/[\w-]+/repositories/[\w-]+", nuget):
        fail("NUGET_REPOSITORY must be projects/<project>/locations/<location>/repositories/<repository>")
    return npm, nuget, values.get("PACKAGE_READER", "")


def fetch(url, headers=None, data=None, opener=None, timeout=60):
    request = urllib.request.Request(url, data=data, headers=headers or {})
    with (opener.open if opener else urllib.request.urlopen)(request, timeout=timeout) as response:
        return response.read()


def access_token(reader):
    token = os.environ.get("CLOUDSDK_AUTH_ACCESS_TOKEN", "")
    if not token:
        try:
            direct = urllib.request.build_opener(urllib.request.ProxyHandler({}))
            token = json.loads(fetch(
                "http://metadata.google.internal/computeMetadata/v1/instance/service-accounts/default/token",
                {"Metadata-Flavor": "Google"}, opener=direct, timeout=5))["access_token"]
        except OSError:
            try:
                token = subprocess.run(["gcloud", "auth", "print-access-token"], check=True, stdout=subprocess.PIPE,
                                       universal_newlines=True).stdout.strip()
            except (OSError, subprocess.CalledProcessError):
                fail("no Google login: run gcloud auth login first")
    if not reader:
        return token
    try:
        return json.loads(fetch(
            "https://iamcredentials.googleapis.com/v1/projects/-/serviceAccounts/"
            + urllib.parse.quote(reader) + ":generateAccessToken",
            {"Authorization": "Bearer " + token, "Content-Type": "application/json"},
            json.dumps({"scope": ["https://www.googleapis.com/auth/cloud-platform"]}).encode()))["accessToken"]
    except urllib.error.HTTPError as error:
        return fail(f"can't act as {reader} ({error.code})")


def write_private(path, content):
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_name(f"{path.name}.{os.getpid()}")
    with os.fdopen(os.open(temporary, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600), "w") as file:
        file.write(content)
    os.replace(temporary, path)


def npm_login(registry, token):
    path = pathlib.Path(os.environ.get("NPM_CONFIG_USERCONFIG") or pathlib.Path.home() / ".npmrc")
    login = "//" + registry.split("//", 1)[1] + ":_authToken="
    kept = [line for line in (path.read_text().splitlines() if path.is_file() else [])
            if not line.startswith(("@jagveer:registry=", login))]
    write_private(path, "\n".join(kept + ["@jagveer:registry=" + registry, login + token]) + "\n")
    print(f"packages: npm installs @jagveer/* from {registry} for the next hour ({path})")


def locked(checkout, name):
    for folder, folders, files in os.walk(checkout):
        folders[:] = sorted(set(folders) - SKIP)
        if name in files:
            path = pathlib.Path(folder) / name
            yield path, json.loads(path.read_text(encoding="utf-8-sig"))


def check_npm_locks(checkout):
    for path, lock in locked(checkout, "package-lock.json"):
        for key, entry in lock.get("packages", {}).items():
            # A link is a workspace of the checkout itself: resolved is its folder.
            if "node_modules/@jagveer/" in key and "resolved" in entry and not entry.get("link"):
                fail(f'{path} ties {key.split("node_modules/")[-1]} to one registry: remove the "resolved" line npm '
                     "added to it (version and integrity stay)")


def content_hash(data):
    return base64.b64encode(hashlib.sha512(data).digest()).decode()


def nuget_files(checkout, repository, token):
    wanted = {}
    for path, lock in locked(checkout, "packages.lock.json"):
        for graph in lock["dependencies"].values():
            for name, entry in graph.items():
                if name.startswith("Jagveer.Platform.") and "contentHash" in entry:
                    version, expected = entry["resolved"], entry["contentHash"]
                    if not re.fullmatch(r"[A-Za-z.]+", name) or not re.fullmatch(r"[0-9A-Za-z.-]+", version):
                        fail(f"{path} has an invalid entry for {name}")
                    if wanted.setdefault((name, version), expected) != expected:
                        fail(f"{path} locks other contents of {name} {version} than another project")
    for (name, version), expected in sorted(wanted.items()):
        target = checkout / "backend/vendor" / f"{name}.{version}.nupkg"
        if target.is_file() and content_hash(target.read_bytes()) == expected:
            continue
        file = urllib.parse.quote(f"{name}:{version}:{target.name}", safe="")
        try:
            data = fetch(f"https://artifactregistry.googleapis.com/download/v1/{repository}/files/{file}:download?alt=media",
                         {"Authorization": "Bearer " + token})
        except urllib.error.HTTPError as error:
            fail(f"{target.name}: " + {403: "this account can't read the registry", 404: "not published"}.get(
                error.code, f"the registry answered {error.code}"))
        if content_hash(data) != expected:
            fail(f"{target.name}: the registry's file differs from the contentHash in packages.lock.json")
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(data)
        print(f"packages: downloaded {target.name}")
    if wanted:
        print(f"packages: {checkout}/backend/vendor has the {len(wanted)} files its lock files name")


def main(arguments):
    checkouts = [pathlib.Path(path).resolve() for path in arguments] or [pathlib.Path(__file__).resolve().parents[1]]
    npm, nuget, reader = settings()
    for checkout in checkouts:
        if not checkout.is_dir():
            fail(f"no checkout at {checkout}")
        check_npm_locks(checkout)
    token = access_token(reader)
    npm_login(npm, token)
    for checkout in checkouts:
        nuget_files(checkout, nuget, token)


if __name__ == "__main__":
    main(sys.argv[1:])
