"""Offline tests. Never call a host/client launcher."""
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

import tests_cli as cli
from test_queue import Queue


class SystemTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.now = 0
        self.queue = Queue(self.root/"queue.json", lambda: self.now)

    def submit(self):
        return self.queue.submit(["A", "B"], False, self.root)

    def test_autonomous_raid_fixture(self):
        catalog = cli.Catalog()
        host = catalog.cases["mp-raid-autonomous-host"]
        client = catalog.cases["mp-raid-autonomous-client"]
        case = catalog.resolve(host)
        self.assertEqual(case["raidLordFixture"], "RaidTunnelersGuild")
        for bad in (dict(host, raidLordFixture="../RaidTunnelersGuild"),
                    dict(client, raidLordFixture="RaidTunnelersGuild")):
            with self.assertRaises(ValueError):
                catalog.resolve(bad)
        (self.root/"BugfixesAndQoL_Serp").mkdir()
        lord = self.root/cli.CORE/"obj/RaidLordBundle/CustomLords"/case["raidLordFixture"]
        with patch.object(cli, "TESTS", self.root), patch.object(cli, "check_api", return_value={"version": "1.0.0"}), \
                patch.object(cli, "read", return_value={"Dependencies": []}), patch.object(cli, "check_framework_api"):
            with self.assertRaisesRegex(ValueError, "Prepare the raid lord"):
                cli.stage_files([case], self.root, self.root)
            lord.mkdir(parents=True)
            self.assertIn(lord, cli.stage_files([case], self.root, self.root))

    def test_paired_startup_profile(self):
        catalog = cli.Catalog()
        host = catalog.cases["mp-persisted-autosend-host"]
        profile = Path(catalog.resolve(host)["hostStartupProfile"])
        # MessagePack map of two string keys with individually serialized bool values.
        self.assertEqual(profile.read_bytes(), b"\x82\xaeEnableAutoSend\xc4\x01\xc2\xb4EnableClientFeatures\xc4\x01\xc3")
        client = catalog.cases["mp-persisted-autosend-client"]
        self.assertNotIn("hostStartupProfile", catalog.resolve(client))
        for bad in (dict(host, hostStartupProfile="../escape"), dict(host, hostStartupProfile="missing"),
                    dict(client, hostStartupProfile="BugfixesAndQoL_Serp")):
            with self.assertRaises(ValueError):
                catalog.resolve(bad)

    def test_repair_needs_separate_test_plugin(self):
        catalog = cli.Catalog()
        case = catalog.resolve(catalog.cases["mp-save-six-host"])
        (self.root/"SerpsMods_Serp").mkdir()
        with patch.object(cli, "check_api", return_value={"version": "1.0.0"}):
            with self.assertRaisesRegex(ValueError, "missing test plugin .*MakeDesync"):
                cli.stage_files([case], self.root, self.root)
            mod = self.root/"MakeDesync_Serp"
            mod.mkdir()
            (mod/"MakeDesync.dll").touch()
            cli.stage_files([case], self.root, self.root)

    def test_framework_minimum_before_game_start(self):
        info = {"Dependencies": [{"GUID": "APIShared_Serp", "MinimumVersion": "0.100.0"}]}
        with self.assertRaisesRegex(ValueError, "requires APIShared"):
            cli.check_framework_api(info, "0.84.1")
        cli.check_framework_api(info, "0.100.0")
        cli.check_framework_api(info, "0.102.5")

    def test_fifo_series(self):
        q = self.queue
        first, second = self.submit(), self.submit()
        self.assertFalse(q.claim(second))
        self.assertTrue(q.claim(first))
        q.update(first, completed=1)
        self.assertFalse(q.claim(second))
        q.cancel(first)
        self.assertTrue(q.get(first)["cancel"])
        self.assertFalse(q.claim(second))
        q.update(first, state="cancelled", restored=True)
        self.assertTrue(q.claim(second))

    def test_expiry(self):
        first, second = self.submit(), self.submit()
        self.now = 90
        self.assertFalse(self.queue.claim(second))
        self.now = 121
        self.assertTrue(self.queue.claim(second))
        self.assertEqual(self.queue.get(first)["state"], "expired")

    def test_cancel_pending(self):
        first, second = self.submit(), self.submit()
        self.queue.cancel(first)
        self.assertTrue(self.queue.claim(second))

    def test_other_chat_cannot_renew(self):
        with patch.dict(os.environ, CODEX_THREAD_ID="first"):
            key = self.submit()
        args = cli.argparse.Namespace(command="wait", job=key, worker=False, seconds=0)
        with patch.dict(os.environ, CODEX_THREAD_ID="second"), patch.object(cli, "Queue", return_value=self.queue):
            with self.assertRaisesRegex(ValueError, "submitting chat"):
                cli.process(args)
        self.now = 121
        self.assertEqual(self.queue.get(key)["state"], "expired")

    def test_dead_process_blocks_followers(self):
        queue = Queue(self.root/"other.json")
        key = queue.submit(["a"], True, self.root, paired=True)
        next_key = queue.submit(["b"], False, self.root)
        subprocess.run([sys.executable, "-B", "-c",
                        "import sys; from test_queue import Queue; assert Queue(sys.argv[1]).claim(sys.argv[2])",
                        str(queue.path), key], cwd=cli.TOOLS, check=True)
        self.assertFalse(queue.claim(next_key))
        self.assertEqual(queue.get(key)["state"], "recovery")

    def test_tampered_request(self):
        (self.root/"request.json").write_text("{}")
        key = self.submit()
        self.queue.claim(key)
        with patch.dict(os.environ), patch.object(cli, "GAME", self.root), patch.object(cli, "powershell") as ps:
            result = cli.run_series(self.queue, key, self.queue.get(key))
            ps.assert_not_called()
        self.assertEqual(result["state"], "failed")
        self.assertIn("Changed queue request", result["detail"])

    def test_duplicate_and_isolation(self):
        for name, key in [("First","a"), ("Second","A"), ("Other","b")]:
            folder = self.root/name
            folder.mkdir()
            (folder/"suite.json").write_text(json.dumps(dict(suite=name,kind="tool",tests=[dict(id=key,role="tool")])))
        c = cli.Catalog(self.root)
        with self.assertRaises(ValueError):
            c.validate(list(c.cases.values()))
        self.assertEqual(c.resolve(c.cases["b"])["suite"], "Other")

    def test_module_resolution(self):
        c = cli.Catalog()
        case = c.cases["sp-11-tooltip-sizing"]
        self.assertEqual(c.resolve(case)["modules"], [cli.CORE,"SpectatorAcceptance"])
        c.suites["SpectatorAcceptance"]["modules"] = ["SpectatorAcceptance"]
        with self.assertRaisesRegex(ValueError, "Cycle"):
            c.resolve(case)

    def test_sprite_variation(self):
        call = "class A { const int Automatic = 0x0F, Other = 1; const int Named = 0; void B() {\n%s\n} }"
        cases = {
            "x.CreatePrefab(1, F(2, 3), 4, mapper, 5, 0, true);": 1,
            "x.CreatePrefab(1, 2, 3, mapper,\n 5, -1, bIsFree: true);": 1,
            "x.CreatePrefab(1, 2, 3, mapper, 5, a7: 0, bIsFree: true);": 1,
            "x.CreatePrefab(1, 2, 3, mapper, 5, Named, true);": 1,
            "x.CreatePrefab(1, 2, 3, mapper, 5, 0x0F, true);": 0,
            "x.CreatePrefab(1, 2, 3, mapper, 5, 15, true);": 0,
            "x.CreatePrefab(1, 2, 3, mapper, 5, WorldActions.AutomaticSpriteVariation, true);": 0,
            "// variation: direction of the gate\nx.CreatePrefab(1, 2, 3, mapper, 5, 2, true);": 0,
        }
        for text, expected in cases.items():
            with self.subTest(text), tempfile.TemporaryDirectory() as folder:
                source = Path(folder)/"Suite/src"
                source.mkdir(parents=True)
                (source/"A.cs").write_text(call % text, "utf-8")
                self.assertEqual(expected, len(cli.sprite_variation_errors(source.parent)))

    def test_unknown_action(self):
        c = cli.Catalog()
        c.actions.pop("waitmainmenu")
        with self.assertRaisesRegex(ValueError, "providers"):
            c.resolve(c.cases["sp-11-tooltip-sizing"])

    def test_missing_package(self):
        with self.assertRaisesRegex(ValueError, "Missing input"):
            cli.fingerprint([self.root/"missing"])

    def test_api_pair_rejects_mixed_builds(self):
        api = self.root/"BepInEx"
        plugin = api/"plugins/APIShared_Serp"
        plugin.mkdir(parents=True)
        (api/"patchers").mkdir()
        info = dict(GUID="APIShared_Serp", Version="1.2.3")
        for path in [plugin/"info.json", self.root/"info.json"]:
            path.write_text(json.dumps(info))
        pair = dict(Guid=info["GUID"], Version=info["Version"], Schema=1)
        binaries = {"RuntimeSHA256": plugin/"APIShared.dll",
                    "ContentSHA256": plugin/"APIShared.Content.dll",
                    "BootstrapSHA256": api/"patchers/APIShared.DependencyBootstrap.dll"}
        for field, path in binaries.items():
            path.write_bytes(field.encode())
            pair[field] = hashlib.sha256(path.read_bytes()).hexdigest()
        (plugin/"dependency-bootstrap-pair.json").write_text(json.dumps(pair))
        with patch.object(cli, "API", api):
            self.assertEqual(len(cli.check_api(api)["verified"]), 3)
            for field, path in binaries.items():
                path.write_bytes(b"other build")
                with self.assertRaises(ValueError) as error:
                    cli.check_api(api)
                self.assertIn(path.name, str(error.exception))
                path.write_bytes(field.encode())
            (self.root/"info.json").write_text('{"Version":"1.2.4"}')
            with self.assertRaisesRegex(ValueError, "differs from workspace"):
                cli.check_api(api)

    def test_project_reference_cannot_overwrite_runtime_package(self):
        # Query evaluated paths without building or touching a live SDK package.
        for project in ("APIShared.csproj", "bootstrap/APIShared.DependencyBootstrap.csproj"):
            for config in ("Debug", "Release"):
                with self.subTest(project=project, configuration=config):
                    command = ["dotnet", "msbuild", str(cli.API.parent/project), "-nologo",
                               "-getProperty:TargetPath", "-p:APISharedArtifactsRoot=",
                               "-p:Configuration="+config]
                    target = subprocess.check_output(command, encoding="utf-8").strip()
                    self.assertTrue(Path(target).is_absolute())
                    self.assertFalse(Path(target).is_relative_to(cli.API))

    def test_real_catalog(self):
        c = cli.Catalog()
        c.validate(list(c.cases.values()))
        project = (cli.TESTS/cli.CORE/(cli.CORE+".csproj")).read_text("utf-8-sig")
        for group in c.suites:
            if group != cli.CORE:
                self.assertNotIn('Include="'+group+'"', project)


if __name__ == "__main__":
    unittest.main()
