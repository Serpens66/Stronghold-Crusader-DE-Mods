"""Local SHCDE test catalog. Discovery never imports code from a test package."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import time
import uuid

from test_queue import Queue

TOOLS = Path(__file__).resolve().parent
ROOT = TOOLS.parents[2]
TESTS = ROOT / "Testmods"
CORE = "InGameTestFramework"
GUID = CORE + "_Serp"
GAME = Path(r"E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition")
API = ROOT / "APIShared/BepInEx"
queue_root = ROOT
if (ROOT / ".git").is_file():
    common = subprocess.check_output(["git", "-C", str(ROOT), "rev-parse", "--path-format=absolute",
                                      "--git-common-dir"], encoding="utf-8").strip()
    queue_root = Path(common).parent
QUEUE = queue_root / ".work/ingame-queue.json"
SAFE = re.compile(r"[A-Za-z0-9][A-Za-z0-9_.-]{0,95}")


def require(ok, message):
    if not ok:
        raise ValueError(message)


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def identifier(value):
    require(isinstance(value, str) and SAFE.fullmatch(value) and not value.endswith("."), f"Invalid ID {value!r}")
    return value


def sprite_variation_errors(folder):
    """CreatePrefab calls whose sixth argument is a literal other than 0x0F without a "variation:" reason."""
    errors = []
    for path in sorted((folder/"src").rglob("*.cs")):
        source = path.read_text("utf-8-sig")
        for call in re.finditer(r"\.CreatePrefab\(", source):
            depth, start, arguments, index = 1, call.end(), [], call.end()
            while depth and index < len(source):
                char = source[index]
                depth += (char in "([{") - (char in ")]}")
                if depth == 0 or (char == "," and depth == 1):
                    arguments.append(source[start:index].strip())
                    start = index+1
                index += 1
            value = re.sub(r"^\w+\s*:\s*", "", arguments[5]) if len(arguments) > 5 else ""
            constant = re.search(rf"\bconst\s+int\s+{re.escape(value)}\s*=\s*([^;]+);", source) if value.isidentifier() else None
            value = (constant.group(1) if constant else value).strip()
            if not re.fullmatch(r"-?(0[xX][0-9a-fA-F]+|0|[1-9]\d*)", value) or int(value, 0) == 0x0F:
                continue
            line = source.count("\n", 0, call.start())
            if "// variation:" in "\n".join(source.split("\n")[max(0, line-1):source.count("\n", 0, index)+1]):
                continue
            errors.append((f"{path.relative_to(folder.parent)}:{line+1}",
                           f"CreatePrefab gets sprite variation {value}. Use 0x0F (WorldActions.AutomaticSpriteVariation), "
                           "otherwise the building picture is wrong. If the type reads the value as direction or style, "
                           "give the reason in a comment above the call: // variation: ..."))
    return errors


class Catalog:
    def __init__(self, root=TESTS, extra=None):
        self.suites, self.cases, self.actions, self.errors = {}, {}, {}, {}
        files = sorted(root.glob("*/suite.json"))
        if extra:
            extra = Path(extra).resolve()
            require(extra.is_relative_to((ROOT / ".work/t").resolve()), "Temporary suite must be under .work/t")
            files.append(extra / "suite.json")
        for path in files:
            try:
                entry = read(path)
                name = identifier(entry["suite"])
                require(entry["kind"] in ("api", "framework", "tool"), "Unknown suite kind")
                require(path.parent.name == name or path.parent == extra, "Suite must match folder")
                require(name not in self.suites, f"Duplicate suite {name}")
                entry["directory"] = path.parent
                self.suites[name] = entry
                for action in entry.get("actions", []):
                    self.actions.setdefault(action.casefold(), []).append(name)
                for case in entry["tests"]:
                    key = identifier(case["id"]).casefold()
                    require(case["role"] in ("sp", "host", "client", "tool"), "Unknown role")
                    if key in self.cases:
                        other = self.cases[key]["suite"]
                        self.errors[other] = f"Duplicate ID {key} in {name} and {other}"
                        raise ValueError(self.errors[other])
                    self.cases[key] = dict(case, suite=name)
            except (OSError, KeyError, TypeError, ValueError) as error:
                self.errors[path.parent.name] = str(error)

    def select(self, args):
        if args.test:
            result = []
            for name in args.test.split(","):
                require(name.casefold() in self.cases, f"Unknown test {name}")
                result.append(self.cases[name.casefold()])
            return result
        if args.suite:
            require(args.suite not in self.errors, self.errors.get(args.suite))
            require(args.suite in self.suites, f"Unknown suite {args.suite}")
        return [c for c in self.cases.values()
                if (not args.suite or args.suite == c["suite"])
                and (not args.mod or args.mod.lower() in (c["suite"]+" "+c["id"]+" "+" ".join(c.get("mods", []))).lower())]

    def resolve(self, case):
        suite = self.suites[case["suite"]]
        name = case["id"]
        require(case["suite"] not in self.errors, self.errors.get(case["suite"]))
        result = dict(case, kind=suite["kind"], directory=str(suite["directory"]))
        if "raidLordFixture" in case:
            require(suite["kind"] == "framework" and case["role"] == "host" and
                    case["raidLordFixture"] in ("RaidTunnelersGuild", "RaidTunnelersNoGuild", "RaidFarmControl"),
                    "Expected a supported raid fixture on a paired host")
        if "hostStartupProfile" in case:
            require(suite["kind"] == "framework" and case["role"] == "host", "Startup profile requires a paired host")
            guid = identifier(case["hostStartupProfile"])
            profile = suite["directory"]/"Fixtures"/identifier(name)/guid/"settings.msgpack"
            require(profile.resolve().is_relative_to(suite["directory"].resolve()) and
                    profile.is_file() and profile.stat().st_size, f"Missing or invalid profile {profile}")
            result["hostStartupProfile"] = str(profile)
        if suite["kind"] == "tool":
            for entry in case.get("entry", []):
                path = (suite["directory"]/entry).resolve()
                require(path.is_relative_to(suite["directory"]) and path.exists(), f"Missing tool entry {path}")
            return result
        if suite["kind"] == "api":
            result["guid"] = identifier(suite["guid"])
            identifier(case["scenario"])
            directory = suite["directory"]
            require((directory/(case["suite"]+".csproj")).is_file(), f"Missing API project for {name}")
            require(read(directory/"info.json")["GUID"] == result["guid"], f"Plugin GUID mismatch {name}")
            return result
        modules, seen, fixtures = [], set(), set()
        def add(group, stack=()):
            require(group not in stack, f"Cycle {stack} -> {group}")
            if group in modules:
                return
            require(group in self.suites and group not in self.errors, f"Missing or invalid module {group}")
            provider = self.suites[group]
            require(provider["kind"] == "framework" and (provider["directory"]/(group+".csproj")).is_file(),
                    f"Missing module project for {group}")
            for dep in provider.get("modules", []):
                add(dep, stack+(group,))
            modules.append(group)
        add(CORE)
        for group in case.get("modules", []):
            add(group)
        path = suite["directory"] / "scenarios" / (name+".json")
        data = read(path)
        require(data.get("role") == case["role"] and data.get("enabled") is True, f"Invalid role or disabled {path}")
        require(0 < len(data["steps"]) <= 500, f"Step count {name}")
        for i, step in enumerate(data["steps"], 1):
            key = step.get("id", f"{i:03}")
            require(key and key not in seen, f"Duplicate step {name}/{key}")
            seen.add(key)
            action = step["do"]
            owners = self.actions.get(action.casefold(), [])
            require(len(owners) == 1, f"{name}/{key}: {action} has providers {owners}")
            add(owners[0])
            require(isinstance(step.get("args", []), list) and step.get("timeoutMs", 30000) > 0, f"{name}/{key}: arguments or timeout")
            for check in step.get("expect", []):
                require(check.get("marker") and 0 <= check.get("min", 1) <= check.get("max", 2147483647), f"{name}/{key}: expectation")
            for arg in step.get("args", []):
                if str(arg).lower().endswith((".map",".sav",".msv",".trail")):
                    fixtures.add(str(arg))
        result.update(path=str(path), modules=modules, steps=len(seen), fixtures=sorted(fixtures))
        if case["role"] == "host":
            peer = self.cases.get(Path(case["client"]).stem.casefold())
            require(peer and peer["role"] == "client" and peer["id"]+".json" == case["client"], f"Missing client for {name}")
            client = self.resolve(peer)
            result["peer"] = client["path"]
            result["fixtures"] = sorted(fixtures.union(client["fixtures"]))
            result["mods"] = sorted(set(case.get("mods", []) + client.get("mods", [])))
            for group in client["modules"]:
                add(group)
        return result

    def validate(self, selected, suite=None):
        errors = [] if suite else list(self.errors.items())
        cases = []
        groups = {suite} if suite else set(self.suites)
        for case in selected:
            try:
                result = self.resolve(case)
                cases.append(result)
                groups.update(result.get("modules", []))
            except (ValueError, KeyError, OSError, TypeError) as error:
                errors.append((case["id"], str(error)))
        for name in sorted(groups):
            group = self.suites[name]
            errors.extend(sprite_variation_errors(group["directory"]))
            if group["kind"] != "framework":
                continue
            folder = group["directory"]
            files = {p.stem for p in (folder/"scenarios").glob("*.json")}
            tracked = {c["id"] for c in group["tests"]}
            if files != tracked:
                errors.append((name, sorted(files ^ tracked)))
            source = "\n".join(p.read_text("utf-8-sig") for p in (folder/"src").rglob("*.cs"))
            constants = dict(re.findall(r'const string (\w+)\s*=\s*"([^"]+)"', source))
            registrations = [literal or constants.get(symbol, symbol) for literal, symbol in
                             re.findall(r'\bRunner\.Register\(\s*(?:"([^"]+)"|(\w+))\s*,', source)]
            if sorted(registrations) != sorted(group["actions"]):
                errors.append((name, "Registration mismatch", sorted(set(registrations) ^ set(group["actions"]))))
            for key in group["actions"]:
                owners = self.actions[key.casefold()]
                if len(owners) != 1:
                    errors.append((key, owners))
        require(not errors, json.dumps(errors, ensure_ascii=False))
        return cases


def powershell(script, *args, log=None):
    command = ["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", str(script), *map(str,args)]
    subprocess.run(command, cwd=ROOT, check=True, stdout=log, stderr=subprocess.STDOUT)


def check_api(api):
    require(not api.is_relative_to(GAME), "Provide an external APIShared pair")
    plugin = api / "plugins/APIShared_Serp"
    patcher = api / "patchers/APIShared.DependencyBootstrap.dll"
    manifest = plugin/"dependency-bootstrap-pair.json"
    rebuild = (r"Run .\APIShared\build.bat /workspace /tests:full /nopause /noinstall"
               if api == API else "Supply a complete verified -ApiRoot")
    require(manifest.is_file(), f"Missing APIShared package: {manifest}. {rebuild}")
    pair, info = read(manifest), read(plugin/"info.json")
    require(pair["Guid"] == info["GUID"] == "APIShared_Serp" and pair["Schema"] == 1 and
            pair["Version"] == info["Version"], f"Invalid APIShared manifest. {rebuild}")
    if api == API:
        current = read(api.parent/"info.json")["Version"]
        require(current == pair["Version"], f"APIShared {pair['Version']} differs from workspace {current}. {rebuild}")
    files = {"RuntimeSHA256": plugin/"APIShared.dll", "BootstrapSHA256": patcher}
    content = plugin/"APIShared.Content.dll"
    if content.exists() or "ContentSHA256" in pair:
        files["ContentSHA256"] = content
    invalid = [path.name for field, path in files.items()
               if not path.is_file() or hashlib.sha256(path.read_bytes()).hexdigest() != pair.get(field)]
    require(not invalid, f"APIShared {pair['Version']} missing or mismatched: {', '.join(invalid)}. {rebuild}")
    return dict(root=str(api), version=pair["Version"], verified=[p.name for p in files.values()])


def workspace_proof():
    # Use the SDK's own fingerprint and package inventory, including changes
    # that keep the same version. Explicit external packages need no checkout.
    command = ("$ErrorActionPreference='Stop'; [Console]::OutputEncoding=[Text.UTF8Encoding]::new($false); "
               ". ./Shared/Tools/ApiSharedRepository/ApiShared.Common.ps1; "
               "$null=Assert-ApiConsumerPackage $PWD.Path (Resolve-Path ./APIShared/BepInEx/plugins/APIShared_Serp).Path")
    result = subprocess.run(["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass",
                             "-Command", command], cwd=ROOT, capture_output=True, encoding="utf-8", errors="replace")
    if result.returncode:
        reason = (result.stderr or result.stdout).strip().splitlines()
        raise ValueError("Workspace SDK proof: " + (" ".join(reason[:2]) or "unavailable") +
                         r" Run .\APIShared\build.bat /workspace /tests:full /nopause /noinstall")


def check_framework_api(info, installed):
    for dep in info.get("Dependencies", []):
        if dep["GUID"] == "APIShared_Serp" and dep.get("MinimumVersion"):
            minimum = dep["MinimumVersion"]
            require(tuple(map(int, installed.split("."))) >= tuple(map(int, minimum.split("."))),
                    f"{CORE} requires APIShared >= {minimum}, supplied {installed}")


def stage_files(cases, layout, api):
    version = check_api(api)["version"]
    if any(case["kind"] == "framework" for case in cases):
        check_framework_api(read(TESTS/CORE/"BepInEx/plugins"/GUID/"info.json"), version)
    paths = {api/"plugins/APIShared_Serp", api/"patchers/APIShared.DependencyBootstrap.dll", layout}
    for case in cases:
        require(case["kind"] != "tool" and not case.get("manual"), f"Special workflow: {case}")
        require(case["role"] != "client", "Select the host for a paired test")
        for mod in case.get("mods", []):
            require((layout/(mod+"_Serp")).is_dir() or (layout/"SerpsMods_Serp").is_dir(), f"{case['id']}: missing {mod}")
        for plugin in case.get("testPlugins", []):
            dll = layout/(identifier(plugin)+"_Serp")/(plugin+".dll")
            require(dll.is_file(), f"{case['id']}: missing test plugin {dll}")
        if case["kind"] == "api":
            package = Path(case["directory"])/"obj/TestPackage"/case["guid"]
            dll = package/(case["suite"]+".dll")
            stamp = package.parent/"verified.txt"
            require(stamp.exists() and dll.exists() and stamp.read_text() == hashlib.sha256(dll.read_bytes()).hexdigest().upper(),
                    f"Run Tests.ps1 build -Suite {case['suite']} before staging")
            paths.add(package)
        else:
            paths.add(TESTS / CORE / "BepInEx/plugins" / GUID)
            paths.add(Path(case["path"]))
            if "hostStartupProfile" in case:
                paths.add(Path(case["hostStartupProfile"]))
            if "raidLordFixture" in case:
                lord = TESTS/CORE/"obj/RaidLordBundle/CustomLords"/case["raidLordFixture"]
                require(lord.is_dir(), "Prepare the raid lord with New-RaidPairedScenarios.ps1 first")
                paths.add(lord)
            if "peer" in case:
                paths.add(Path(case["peer"]))
            for module in case["modules"]:
                if module != CORE:
                    paths.add(TESTS / module / "obj/module" / (module+".dll"))
    return sorted(paths)


def fingerprint(paths):
    digest = hashlib.sha256()
    for path in paths:
        require(not path.is_symlink() and not os.path.isjunction(path), f"Linked input {path}")
        require(path.exists(), f"Missing input: {path}")
        for file in sorted(path.rglob("*")) if path.is_dir() else [path]:
            require(not file.is_symlink() and not os.path.isjunction(file), f"Linked input {file}")
            if file.is_file():
                digest.update(str(file).encode())
                with file.open("rb") as stream:
                    digest.update(hashlib.file_digest(stream, "sha256").digest())
    return digest.hexdigest()


def new_directory():
    command = ". ./Shared/Tools/Paths/WorkPaths.ps1; New-ShortWorkDirectory -Root $PWD -Kind t -Name ingame"
    output = subprocess.check_output(["powershell.exe","-NoProfile","-Command",command], cwd=ROOT)
    return Path(output.decode("utf-8").strip())


def run_series(queue, key, job):
    folder = Path(job["evidence"])
    cases = []
    paired = "client" in job["resources"]
    state, recovery, detail = "failed", False, ""
    pair = TESTS/CORE/"tools/Run-Paired.ps1"
    staged = folder/"layout"
    held = False
    os.environ["SHCDE_TEST_JOB"] = key
    with (folder/"runner.log").open("ab") as log:
        try:
            raw = (folder/"request.json").read_bytes()
            require(hashlib.sha256(raw).hexdigest() == job["request_hash"], "Changed queue request")
            request = json.loads(raw)
            cases, layout = request["cases"], Path(request["layout"])
            api = Path(request["api"])
            common = ["-ApiPluginPackage", api/"plugins/APIShared_Serp",
                      "-ApiPatcherPackage", api/"patchers/APIShared.DependencyBootstrap.dll"]
            require(fingerprint(stage_files(cases, layout, api)) == request["digest"], "Changed inputs while queued")
            roots = [GAME]
            if paired:
                roots.append(Path(r"\\LENOVO_SERP\Stronghold Crusader Definitive Edition"))
            for root in roots:
                entries = {p.name.casefold() for p in (root/"BepInEx").iterdir()}
                if entries.intersection({"serpautomationrollback", "serpseriesrollback"}):
                    recovery = True
                    raise ValueError(f"Prior rollback present: {root}")
            series = []
            spec = folder/'series.json'
            if paired:
                shutil.copytree(layout, staged)
            for i, case in enumerate(cases):
                if queue.get(key)["cancel"]:
                    state = "cancelled"
                    break
                if paired or len(cases)==1:
                    queue.update(key, current=case["id"])
                package = Path(case["directory"])/"obj/TestPackage"/case.get("guid",GUID)
                if case["kind"] == "framework":
                    package = (staged if paired else folder/str(i)) / GUID
                    if package.exists():
                        # Only our validated, private staging copy is replaced.
                        require(package.resolve() == folder.resolve()/"layout"/GUID, "Unexpected package path")
                        shutil.rmtree(package)
                    shutil.copytree(TESTS/CORE/"BepInEx/plugins"/GUID, package)
                    modules = package/"Modules"
                    modules.mkdir()
                    for module in case["modules"]:
                        if module != CORE:
                            shutil.copy2(TESTS/module/"obj/module"/(module+".dll"), modules)
                if paired:
                    held = True
                    profile = ["-HostStartupProfile", case["hostStartupProfile"]] if "hostStartupProfile" in case else []
                    if "raidLordFixture" in case:
                        profile.extend(["-RaidLordFixture", case["raidLordFixture"]])
                    powershell(pair, *profile, "-HostScenario",case["path"],"-ClientScenario",case["peer"],
                               "-PluginLayout",staged,*common,"-KeepLayout",log=log)
                else:
                    params = dict(GameDir=str(GAME), ModGuid=case.get("guid",GUID),ModPackage=str(package),
                                  PluginLayout=str(layout),ApiPluginPackage=str(common[1]),ApiPatcherPackage=str(common[3]),
                                  Scenario=case.get("scenario",case["id"]),OutputDirectory=str(folder),
                                  TimeoutSeconds=request["timeout"])
                    if case["kind"] == "framework":
                        params["FrameworkScenario"] = case["path"]
                    if "locale" in case:
                        params["FrameworkLocale"] = case["locale"]
                    series.append(params)
                    if len(series) < len(cases):
                        continue
                    if len(series)==1:
                        switches = [arg for k,v in params.items() for arg in ("-"+k,v)]
                        powershell(TOOLS/"Invoke-InGameTest.ps1",*switches,"-HiddenDesktop",log=log)
                    else:
                        spec.write_text(json.dumps(series,indent=2),encoding="utf-8")
                        powershell(TOOLS/"Invoke-TestSeries.ps1","-Request",spec,log=log)
                queue.update(key, completed=i+1)
            else:
                state = "passed"
        except (Exception, KeyboardInterrupt) as error:
            detail = str(error) or "Interrupted"
        finally:
            if held:
                try:
                    powershell(pair, "-RestoreLayout", log=log)
                except (Exception, KeyboardInterrupt) as error:
                    recovery = True
                    detail += f" Restore failed: {error}"
            recovery |= any((GAME/"BepInEx"/p).exists() for p in ("SerpAutomationRollback","SerpSeriesRollback"))
            if queue.get(key)["cancel"] and state != "passed":
                state = "cancelled"
            queue.update(key, state="recovery" if recovery else state, result=state, detail=detail,
                         restored=not recovery, finished=time.time())
            if not recovery:
                for path in [staged] + [folder/str(i) for i in range(len(cases))]:
                    if path.exists() and path.resolve().parent == folder.resolve():
                        shutil.rmtree(path)
    return queue.get(key)


def process(args):
    queue = Queue(QUEUE)
    if args.command == "recover":
        require(args.job and args.proof, "Specify -Job and -Proof with a verified restoration report")
        job = queue.get(args.job)
        require(job["state"] == "recovery", "Not awaiting recovery")
        proof = Path(args.proof).resolve()
        require(proof.parent == Path(job["evidence"]).resolve(), "Keep proof in the evidence directory")
        report = read(proof)
        require(report["job"] == args.job and report["verified"] == job["resources"] and report["evidence"],
                "Confirm verified installation(s) and evidence")
        powershell(TOOLS/"Confirm-TestRecovery.ps1", *(["-Paired"] if "client" in job["resources"] else []))
        return queue.confirm_restored(args.job, str(proof))
    if args.command == "status":
        report = queue.get(args.job)
        for job in ([report] if args.job else report):
            marker = Path(job["evidence"])/"series.json.completed"
            if marker.exists():
                job["completed"] = int(marker.read_text())
                if job["state"] == "running" and job["completed"] < len(job["tests"]):
                    job["current"] = job["tests"][job["completed"]]
        return report
    if args.command == "cancel":
        return queue.cancel(args.job)
    if args.command == "wait":
        job = queue.get(args.job)
        thread = os.environ.get("CODEX_THREAD_ID")
        if thread and not job["detached"] and not job.get("owner", "submitter-").startswith("submitter-"):
            require(thread == job["owner"], "Only the submitting chat can renew this reservation")
        require(job["detached"] == args.worker, "Worker mode must match submission")
        deadline = time.monotonic()+args.seconds
        while not queue.claim(args.job):
            if time.monotonic() >= deadline and not args.worker:
                return queue.get(args.job)
            time.sleep(2)
        return run_series(queue,args.job,job)
    catalog = Catalog(extra=args.extra)
    selected = catalog.select(args)
    if args.command == "list":
        return dict(tests=selected, errors=catalog.errors)
    if args.command == "show":
        return [catalog.resolve(c) for c in selected]
    if args.command == "doctor":
        api = Path(args.api).resolve()
        sdk = check_api(api)
        if api == API:
            workspace_proof()
        sdk["workspaceProofChecked"] = api == API
        cases = catalog.validate(selected, args.suite)
        return dict(state="validated", api=sdk, entries=len(cases), reservations=queue.get())
    if args.command == "validate":
        cases = catalog.validate(selected,args.suite)
        return dict(state="validated", count=len(cases), suites=len({c["suite"] for c in cases}),
                    steps=sum(c.get("steps",0) for c in cases))
    require(args.test or args.suite, "Specify -Test or -Suite")
    if args.command == "run" and not args.test:
        selected = [c for c in selected if not c.get("draft") and not c.get("requiresDraft") and not c.get("manual")]
        if args.role:
            selected = [c for c in selected if c["role"] == args.role]
    cases = [catalog.resolve(c) for c in selected if args.test or c["role"] != "client"]
    folders = {catalog.suites[name]["directory"] for c in cases for name in [c["suite"], *c.get("modules", [])]}
    variations = [error for folder in sorted(folders) for error in sprite_variation_errors(folder)]
    require(not variations, json.dumps(variations, ensure_ascii=False))
    if args.command == "build" and args.suite and not cases:
        require(catalog.suites[args.suite]["kind"] == "framework", "No framework module")
        require(args.suite == CORE or catalog.suites[args.suite].get("actions"), "No framework module")
        cases = [{"modules":[CORE,args.suite]}]
    require(cases, "No runnable cases")
    if args.command == "build":
        check_api(Path(args.api).resolve())
        if all(c.get("kind") == "api" for c in cases):
            suites = list(dict.fromkeys(c["suite"] for c in cases))
            for suite in suites:
                powershell(TOOLS/"Build-ApiTest.ps1", "-Suite", suite, "-ApiSharedDir",
                           Path(args.api).resolve()/"plugins/APIShared_Serp", log=sys.stderr if args.json else None)
            return dict(state="built", suites=suites)
        require(all(c.get("modules") for c in cases), "Build API and framework projects separately")
        groups = list(dict.fromkeys(m for c in cases for m in c.get("modules",[])))
        require(groups, "Use the specialized build.bat for this standalone suite")
        powershell(TOOLS/"Build-TestModules.ps1","-Groups",",".join(groups),"-ApiSharedDir",Path(args.api).resolve()/"plugins/APIShared_Serp",log=sys.stderr if args.json else None)
        return dict(state="built", modules=groups)
    require(len({c["role"] for c in cases}) == 1, "Select a series with one installation mode")
    if args.dryrun and not args.layout:
        return dict(state="plan", cases=cases, packagesChecked=False)
    require(args.layout, "Supply the external plugin directory with -PluginLayout")
    layout = Path(args.layout).resolve()
    require((layout/"000shcdese").is_dir() and not layout.is_relative_to(GAME), "External layout must contain 000shcdese")
    for reserved in {GUID, "UiAcceptance_Serp", "APIShared_Serp", *(c.get("guid",GUID) for c in cases)}:
        require(not (layout/reserved).exists(), f"Omit {reserved} from the layout. The runner stages test packages and APIShared.")
    if args.locale:
        for c in cases:
            if "locale" in c:
                c["locale"] = args.locale
    api = Path(args.api).resolve()
    require(not api.is_relative_to(GAME), "Provide an external APIShared pair")
    paths = stage_files(cases, layout, api)
    request = dict(api=str(api), cases=cases,layout=str(layout),timeout=args.timeout,digest=fingerprint(paths))
    if args.dryrun:
        return dict(state="preview", **request)
    folder = new_directory()
    (folder/"request.json").write_text(json.dumps(request,indent=2),encoding="utf-8")
    key = queue.submit([c["id"] for c in cases],args.detached,folder,cases[0]["role"]=="host",
                       hashlib.sha256((folder/"request.json").read_bytes()).hexdigest())
    if args.detached:
        subprocess.Popen([sys.executable,"-B",__file__,"wait","-Job",key,"-Worker"],cwd=ROOT,
                         creationflags=subprocess.CREATE_NO_WINDOW | subprocess.CREATE_NEW_PROCESS_GROUP,
                         stdin=subprocess.DEVNULL,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
    elif queue.claim(key):
        return run_series(queue,key,queue.get(key))
    return queue.get(key)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("command",choices=["list","show","validate","doctor","build","run","status","wait","cancel","recover"])
    for label in ["Suite","Test","Mod","Job","Extra","Proof"]:
        parser.add_argument("-"+label,dest=label.lower())
    parser.add_argument("-Role",dest="role",choices=["sp","host"])
    parser.add_argument("-Locale",dest="locale",choices=["de-DE","en-US"])
    parser.add_argument("-ApiRoot",dest="api",default=str(API))
    parser.add_argument("-PluginLayout",dest="layout")
    for flag in ["Detached","Worker","DryRun","Json"]:
        parser.add_argument("-"+flag,action="store_true",dest=flag.lower())
    parser.add_argument("-Seconds",type=int,default=30,dest="seconds")
    parser.add_argument("-Timeout",type=int,default=900,dest="timeout")
    args = parser.parse_args()
    try:
        require(0 <= args.seconds <= 90 and 1 <= args.timeout <= 86400, "Invalid wait or timeout")
        require(not (args.test and args.suite), "Specify either -Test or -Suite")
        if args.command in ("wait","cancel"):
            require(args.job, "Specify -Job")
        result = process(args)
        if args.command == "list" and not args.json:
            for case in result["tests"]:
                print(f"{case['suite']:32} {case['role']:8} {case['id']}")
            if result["errors"]:
                print(result["errors"],file=sys.stderr)
        else:
            print(json.dumps(result,ensure_ascii=False,indent=None if args.json else 2))
        if args.command != "recover" and isinstance(result,dict) and result.get("state") in ("failed","recovery","expired","cancelled"):
            return 1
        return 0
    except (ValueError,TypeError,KeyError,OSError,subprocess.CalledProcessError) as error:
        print(json.dumps({"error":str(error)},ensure_ascii=False),file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
