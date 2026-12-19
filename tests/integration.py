"""Run after building the bridge in Release mode: python tests/integration.py."""

import hashlib
import ctypes
import json
import os
from pathlib import Path
import socket
import subprocess
import tempfile
import threading
import time
import unittest
from datetime import datetime, timedelta, timezone
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.error import HTTPError, URLError
from urllib.request import Request, urlopen


ROOT = Path(__file__).resolve().parents[1]
BRIDGE = ROOT / "src/DownloadManager.Bridge/bin/Release/net10.0/DownloadManager.Bridge.dll"
DESKTOP = ROOT / "src/DownloadManager.Desktop/bin/Release/net10.0-windows/DownloadManager.Desktop.dll"
DATA = hashlib.shake_256(b"deterministic fixture").digest(9 * 1024 * 1024 + 13)
LARGE_DATA = DATA + DATA
EXPECTED_HASH = hashlib.sha256(DATA).digest()
ETAG = '"fixture-v1"'
MEDIA_TOOLS = os.getenv("DM_TEST_TOOLS")


class Origin(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    lock = threading.Lock()
    requests = []
    dropped = set()
    active_ranges = 0
    peak_ranges = 0
    media = None

    def log_message(self, *_args):
        pass

    def handle(self):
        try:
            super().handle()
        except ConnectionError:
            pass

    def do_GET(self):
        if self.path.startswith("/media/") and self.media is not None:
            path = self.media / Path(self.path).name
            if not path.is_file():
                return self.respond(404, b"")
            mime = {".m3u8": "application/vnd.apple.mpegurl", ".mpd": "application/dash+xml",
                    ".mp4": "video/mp4", ".m4s": "video/iso.segment", ".ts": "video/mp2t"}
            return self.respond(200, path.read_bytes(), mime=mime[path.suffix], attachment=False)
        range_header = self.headers.get("Range")
        with self.lock:
            self.requests.append((self.path, range_header, self.headers.get("If-Match")))
        if self.path == "/expired":
            return self.respond(403, b"")
        if self.path == "/login":
            return self.respond(200, b"<html>Sign in</html>", mime="text/html")
        if self.path == "/empty":
            if range_header:
                return self.respond(416, b"", headers={"Content-Range": "bytes */0"})
            return self.respond(200, b"")
        data = LARGE_DATA if self.path == "/sixteen" else DATA
        if not range_header or self.path == "/single":
            return self.respond(200, data)
        start, end = map(int, range_header.removeprefix("bytes=").split("-"))
        payload = memoryview(data)[start:end + 1]
        headers = {"Content-Range": f"bytes {start}-{end}/{len(data)}"}
        if self.path != "/no-tag":
            headers["ETag"] = ETAG
        if start == end == 0:
            return self.respond(206, payload, headers=headers)
        if self.path == "/changes":
            headers["ETag"] = '"fixture-v2"'
        if self.path == "/ignored-after-probe":
            return self.respond(200, DATA)
        with self.lock:
            type(self).active_ranges += 1
            type(self).peak_ranges = max(type(self).peak_ranges, type(self).active_ranges)
            drop = self.path == "/drop" and start == 0 and self.path not in self.dropped
            if drop:
                self.dropped.add(self.path)
        try:
            self.respond(206, payload, headers=headers, drop=drop, slow=self.path in ("/pause", "/direct", "/sixteen"))
        finally:
            with self.lock:
                type(self).active_ranges -= 1

    def respond(self, status, payload, *, headers=None, mime="application/octet-stream", drop=False, slow=False,
                attachment=True):
        self.send_response(status)
        self.send_header("Content-Length", str(len(payload)))
        self.send_header("Content-Type", mime)
        if attachment:
            self.send_header("Content-Disposition", 'attachment; filename="fixture.bin"')
        for name, value in (headers or {}).items():
            self.send_header(name, value)
        try:
            self.end_headers()
            if drop:
                self.wfile.write(payload[:65536])
                self.connection.shutdown(socket.SHUT_RDWR)
                self.close_connection = True
                return
            for index in range(0, len(payload), 65536):
                self.wfile.write(payload[index:index + 65536])
                if slow:
                    time.sleep(0.025)
        except OSError:
            self.close_connection = True


class Integration(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory(prefix="dm-integration-")
        self.addCleanup(self.directory.cleanup)
        self.state = Path(self.directory.name).resolve()
        self.origin = ThreadingHTTPServer(("127.0.0.1", 0), Origin)
        self.addCleanup(self.origin.server_close)
        threading.Thread(target=self.origin.serve_forever, daemon=True).start()
        self.addCleanup(self.origin.shutdown)
        self.url = f"http://127.0.0.1:{self.origin.server_port}"
        with socket.socket() as probe:
            probe.bind(("127.0.0.1", 0))
            self.port = probe.getsockname()[1]
        with Origin.lock:
            Origin.requests.clear()
            Origin.dropped.clear()
            Origin.peak_ranges = 0
            Origin.media = None
        self.process = None
        self.addCleanup(self.stop_bridge)
        self.start_bridge()

    def start_bridge(self):
        self.process = subprocess.Popen(
            ["dotnet", str(BRIDGE)],
            env={**os.environ, "DM_DATA_DIR": str(self.state), "DM_PORT": str(self.port),
                 "DM_DOWNLOAD_DIR": str(self.state / "output"), "DM_MEDIA_AUTO_INSTALL": "0",
                 **({"DM_TOOLS_DIR": MEDIA_TOOLS} if MEDIA_TOOLS else {})},
            stdout=subprocess.DEVNULL,
        )
        self.wait_for(lambda: (self.state / "bridge.token").exists())
        self.secret = (self.state / "bridge.token").read_text()
        self.wait_for(lambda: self.api("/health")[0] == 200)

    def stop_bridge(self):
        if self.process and self.process.poll() is None:
            self.process.terminate()
            self.process.wait(timeout=10)

    def wait_for(self, condition):
        deadline = time.monotonic() + 20
        while time.monotonic() < deadline:
            try:
                result = condition()
                if result:
                    return result
            except URLError:
                pass
            if self.process and self.process.poll() is not None:
                self.fail(f"Bridge stopped with exit code {self.process.returncode}")
            time.sleep(0.05)
        self.fail("Timed out waiting for the expected state")

    def api(self, path, body=None, *, authorized=True, origin=None):
        headers = {"Content-Type": "application/json"}
        if authorized:
            headers["Authorization"] = "Bearer " + self.secret
        if origin:
            headers["Origin"] = origin
        request = Request(f"http://127.0.0.1:{self.port}/v1{path}",
                          data=None if body is None else json.dumps(body).encode(), headers=headers)
        try:
            with urlopen(request, timeout=5) as response:
                return response.status, json.load(response)
        except HTTPError as error:
            return error.code, None

    def add(self, path, **options):
        status, job = self.api("/downloads", {"url": self.url + path, "connections": 8, **options})
        self.assertEqual(status, 202)
        return f"/downloads/{job['id']}"

    def state_of(self, path, expected):
        def check():
            status, job = self.api(path)
            self.assertEqual(status, 200)
            if job["status"] in {"completed", "failed", "needs_url", "paused"}:
                self.assertEqual(job["status"], expected, job)
            return job if job["status"] == expected else None
        return self.wait_for(check)

    def assert_file(self, job, payload=DATA):
        actual = Path(job["outputPath"])
        self.assertEqual(job["size"], len(payload))
        expected = EXPECTED_HASH if payload is DATA else hashlib.sha256(payload).digest()
        self.assertEqual(hashlib.sha256(actual.read_bytes()).digest(), expected)
        return actual

    def test_parallel_retry_and_authentication(self):
        self.assertEqual(self.api("/health", authorized=False)[0], 401)
        self.assertEqual(self.api("/health", origin="https://website.example")[0], 403)
        self.assertEqual(self.api("/downloads", {"url": "file:///C:/Windows"})[0], 400)
        self.assertEqual(self.api("/downloads", {"url": self.url + "/direct", "connections": 33})[0], 400)
        self.assertEqual(self.api("/downloads", {
            "url": self.url + "/login", "verifyBrowserDownload": True,
        })[0], 422)
        path = self.add("/drop", fileName="CON.bin")
        self.assertEqual(self.assert_file(self.state_of(path, "completed")).name, "_CON.bin")
        ranges = [(header, tag) for endpoint, header, tag in Origin.requests if endpoint == "/drop"]
        self.assertGreater(Origin.peak_ranges, 1)
        self.assertEqual(sum(tag == ETAG for _, tag in ranges), 9)
        self.assertTrue(any(header and header.startswith("bytes=65536-") for header, _ in ranges))

    def test_pause_restart_and_resume(self):
        path = self.add("/pause")
        self.wait_for(lambda: any(file.stat().st_size >= 65536
                                   for file in (self.state / "output/.parts").glob("*/*part-*")
                                   if file.exists()))
        self.assertEqual(self.api(path + "/pause", {})[0], 200)
        self.state_of(path, "paused")
        self.stop_bridge()
        self.start_bridge()
        self.state_of(path, "paused")
        initial_requests = len(Origin.requests)
        self.assertEqual(self.api(path + "/resume", {})[0], 200)
        self.assert_file(self.state_of(path, "completed"))
        changed_offsets = {header for _, header, tag in Origin.requests[initial_requests:] if tag == ETAG}
        span = len(DATA) // 8
        self.assertTrue(any(int(header[6:].split("-")[0]) % span for header in changed_offsets))

    def test_fallback_and_expired_link(self):
        for endpoint in ("/single", "/no-tag", "/ignored-after-probe", "/empty"):
            with self.subTest(endpoint=endpoint):
                path = self.add(endpoint)
                self.assert_file(self.state_of(path, "completed"), b"" if endpoint == "/empty" else DATA)
        path = self.add("/expired")
        self.state_of(path, "needs_url")
        self.assertEqual(self.api(path + "/resume", {})[0], 409)
        self.assertEqual(self.api(path + "/resume", {"url": self.url + "/single"})[0], 200)
        self.assert_file(self.state_of(path, "completed"))

    def test_changed_representation_is_not_published(self):
        path = self.add("/changes")
        job = self.state_of(path, "failed")
        self.assertIsNone(job["outputPath"])
        self.assertFalse((self.state / "output" / job["id"].replace("-", "")).exists())

    def test_capture_schedule_cancel_and_bandwidth(self):
        self.assertEqual(self.api("/desktop/snapshot")[0], 200)
        path = self.add("/direct", fromBrowser=True, verifyBrowserDownload=True)
        status, draft = self.api(path)
        self.assertEqual(status, 200)
        self.assertEqual(draft["status"], "awaiting_confirmation")
        self.assertEqual(draft["fileName"], "fixture.bin")
        self.assertEqual(draft["size"], len(DATA))
        self.assertEqual(self.api("/settings/bandwidth", {"kiBPerSecond": 256})[0], 200)
        destination = self.state / "chosen folder"
        scheduled = datetime.now(timezone.utc) + timedelta(seconds=2)
        status, confirmed = self.api(path + "/confirm", {
            "directory": str(destination), "scheduledAt": scheduled.isoformat(),
        })
        self.assertEqual(status, 200)
        self.assertEqual(confirmed["status"], "scheduled")
        self.state_of(path, "downloading")
        self.wait_for(lambda: self.api(path)[1]["receivedBytes"] > 0)
        self.assertLess(self.api(path)[1]["receivedBytes"], len(DATA) // 3)
        self.assertEqual(self.api(path + "/cancel", {})[0], 200)
        self.state_of(path, "cancelled")
        self.assertFalse((destination / ".parts" / draft["id"].replace("-", "")).exists())
        self.stop_bridge()
        self.start_bridge()
        self.assertEqual(self.api("/desktop/snapshot")[1]["bandwidthKiB"], 256)
        self.assertEqual(self.api("/settings/bandwidth", {"kiBPerSecond": 0})[0], 200)
        finished = self.add("/single", directory=str(destination), fileName="x" * 200 + ".bin")
        saved = self.assert_file(self.state_of(finished, "completed"))
        self.assertEqual(saved.parent.resolve(), destination.resolve())
        self.assertEqual(saved.suffix, ".bin")
        dup1 = self.add("/single", directory=str(destination), fileName="dup.bin")
        saved1 = self.assert_file(self.state_of(dup1, "completed"))
        self.assertEqual(saved1.resolve(), (destination / "dup.bin").resolve())
        dup2 = self.add("/single", directory=str(destination), fileName="dup.bin")
        saved2 = self.assert_file(self.state_of(dup2, "completed"))
        self.assertEqual(saved2.resolve(), (destination / "dup (1).bin").resolve())
        keep = self.add("/pause", directory=str(destination), fileName="keep.bin")
        keep_id = keep.rsplit("/", 1)[-1].replace("-", "")
        self.wait_for(lambda: any(file.stat().st_size >= 65536
                                   for file in (destination / ".parts" / keep_id).glob("part-*")
                                   if file.exists()))
        self.assertEqual(self.api(keep + "/cancel", {"deleteParts": False})[0], 200)
        self.state_of(keep, "cancelled")
        self.assertTrue((destination / ".parts" / keep_id).exists())
        self.assertEqual(self.api(keep + "/resume", {})[0], 200)
        self.assertEqual(self.assert_file(self.state_of(keep, "completed")).name, "keep.bin")
        status, cleared = self.api("/downloads/clear-finished", {})
        self.assertEqual(status, 200)
        self.assertGreaterEqual(cleared["removed"], 4)
        self.assertEqual(self.api("/downloads")[1], [])

    def test_pro_polish_endpoints(self):
        dest = self.state / "batch"
        status, batch = self.api("/media/batch", {
            "items": [
                {"url": self.url + "/single", "title": "first.bin"},
                {"url": self.url + "/pause", "title": "second.bin"},
            ],
            "mode": "direct",
            "directory": str(dest),
        })
        self.assertEqual(status, 200)
        self.assertEqual(batch["added"], 2)
        self.assertEqual(batch["failed"], 0)
        jobs = self.api("/downloads")[1]
        self.assertEqual(len(jobs), 2)
        first = next(j for j in jobs if j["fileName"] == "first.bin")
        second = next(j for j in jobs if j["fileName"] == "second.bin")
        self.assert_file(self.state_of(f"/downloads/{first['id']}", "completed"))

        self.wait_for(lambda: self.api(f"/downloads/{second['id']}")[1]["status"] == "downloading")
        status, paused = self.api("/downloads/pause-all", {})
        self.assertEqual(status, 200)
        self.assertGreaterEqual(paused["count"], 1)
        self.state_of(f"/downloads/{second['id']}", "paused")
        status, resumed = self.api("/downloads/resume-all", {})
        self.assertEqual(status, 200)
        self.assertGreaterEqual(resumed["count"], 1)
        second_done = self.state_of(f"/downloads/{second['id']}", "completed")
        self.assert_file(second_done)

        renamed = dest / "renamed-first.bin"
        Path(self.api(f"/downloads/{first['id']}")[1]["outputPath"]).rename(renamed)
        status, updated = self.api(f"/downloads/{first['id']}/path", {
            "outputPath": str(renamed),
            "fileName": "renamed-first.bin",
        })
        self.assertEqual(status, 200)
        self.assertEqual(Path(updated["outputPath"]).resolve(), renamed.resolve())

        status, _ = self.api(f"/downloads/{first['id']}/remove", {"deleteFile": False})
        self.assertEqual(status, 200)
        self.assertTrue(renamed.is_file())

        status, _ = self.api(f"/downloads/{second['id']}/redownload", {})
        self.assertEqual(status, 200)
        self.assert_file(self.state_of(f"/downloads/{second['id']}", "completed"))
        second_path = Path(self.api(f"/downloads/{second['id']}")[1]["outputPath"])
        self.assertTrue(second_path.is_file())
        status, _ = self.api(f"/downloads/{second['id']}/remove", {"deleteFile": True})
        self.assertEqual(status, 200)
        self.assertFalse(second_path.exists())

    @unittest.skipUnless(os.name == "nt" and DESKTOP.is_file(), "Build the WPF project in Release mode.")
    def test_desktop_connects_and_opens_capture_dialog(self):
        import ctypes.wintypes as win

        process = subprocess.Popen(
            ["dotnet", str(DESKTOP)],
            env={**os.environ, "DM_DATA_DIR": str(self.state), "DM_PORT": str(self.port)},
            stdout=subprocess.DEVNULL,
            stderr=subprocess.PIPE,
        )

        def close():
            if process.poll() is None:
                process.terminate()
            process.communicate(timeout=10)
        self.addCleanup(close)
        user32 = ctypes.WinDLL("user32")
        callback_type = ctypes.WINFUNCTYPE(win.BOOL, win.HWND, win.LPARAM)
        user32.EnumWindows.argtypes = [callback_type, win.LPARAM]
        user32.GetWindowThreadProcessId.argtypes = [win.HWND, ctypes.POINTER(win.DWORD)]
        user32.GetWindowTextW.argtypes = [win.HWND, win.LPWSTR, ctypes.c_int]

        def find_window(title):
            self.assertIsNone(process.poll(), process.stderr.read().decode(errors="replace") if process.poll() is not None else None)
            matches = []
            @callback_type
            def capture(hwnd, _data):
                owner = win.DWORD()
                user32.GetWindowThreadProcessId(hwnd, ctypes.byref(owner))
                if owner.value == process.pid:
                    text = ctypes.create_unicode_buffer(256)
                    user32.GetWindowTextW(hwnd, text, len(text))
                    if text.value == title:
                        matches.append(hwnd)
                return True
            user32.EnumWindows(capture, 0)
            return next(iter(matches), None)

        self.wait_for(lambda: find_window("Download Manager"))
        time.sleep(1.1)
        path = self.add("/single", fromBrowser=True)
        self.state_of(path, "awaiting_confirmation")
        self.wait_for(lambda: find_window("Download Setup"))

    @unittest.skipUnless(os.name == "nt" and DESKTOP.is_file(), "Build the WPF project in Release mode.")
    def test_desktop_starts_bridge_when_port_is_free(self):
        self.stop_bridge()
        self.process = None
        token_path = self.state / "bridge.token"
        token_path.unlink()
        desktop = subprocess.Popen(
            ["dotnet", str(DESKTOP)],
            env={**os.environ, "DM_DATA_DIR": str(self.state), "DM_PORT": str(self.port), "DM_MEDIA_AUTO_INSTALL": "0"},
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
        )

        def stop_desktop_tree():
            if desktop.poll() is None:
                subprocess.run(["taskkill", "/PID", str(desktop.pid), "/T", "/F"], capture_output=True, check=True)
                desktop.wait(timeout=10)
        self.addCleanup(stop_desktop_tree)
        self.wait_for(token_path.exists)
        self.secret = token_path.read_text()
        self.wait_for(lambda: self.api("/health")[0] == 200)
        time.sleep(1)
        path = self.add("/single", fromBrowser=True)
        self.state_of(path, "awaiting_confirmation")

    def test_progress_reports_sixteen_real_ranges(self):
        self.assertEqual(self.api("/settings/bandwidth", {"kiBPerSecond": 2048})[0], 200)
        path = self.add("/sixteen", connections=16)
        def with_progress():
            _, job = self.api(path)
            return job if job.get("parts") and job["receivedBytes"] > 0 else None
        live = self.wait_for(with_progress)
        ranges = live["parts"]
        self.assertEqual([part["number"] for part in ranges], list(range(1, 17)))
        self.assertEqual(sum(part["totalBytes"] for part in ranges), len(LARGE_DATA))
        self.assertEqual(sum(part["receivedBytes"] for part in ranges), live["receivedBytes"])
        self.assertTrue(all(0 <= part["receivedBytes"] <= part["totalBytes"] for part in ranges))
        self.assertEqual(self.api(path + "/cancel", {})[0], 200)
        self.state_of(path, "cancelled")

    @unittest.skipUnless(MEDIA_TOOLS, "Set DM_TEST_TOOLS to the folder containing yt-dlp.exe and ffmpeg.exe.")
    def test_real_media_hls_dash_and_audio_export(self):
        ffmpeg = str(Path(MEDIA_TOOLS) / "ffmpeg.exe")
        Origin.media = media = self.state / "media-fixtures"
        media.mkdir()

        def convert(*args):
            proc = subprocess.run([ffmpeg, "-nostdin", "-hide_banner", "-loglevel", "error", "-y", *args],
                                  cwd=media, capture_output=True, text=True, timeout=30)
            self.assertEqual(proc.returncode, 0, proc.stderr)

        convert("-f", "lavfi", "-i", "testsrc2=s=320x180:r=24", "-f", "lavfi", "-i", "sine=f=800",
                "-t", "2", "-c:v", "libx264", "-preset", "ultrafast", "-g", "12", "-c:a", "aac", "fixture.mp4")
        convert("-i", "fixture.mp4", "-c", "copy", "-f", "hls", "-hls_time", "0.5", "-hls_list_size", "0", "stream.m3u8")
        convert("-i", "fixture.mp4", "-vf", "scale=160:90", "-c:v", "libx264", "-preset", "ultrafast",
                "-c:a", "copy", "-f", "hls", "-hls_list_size", "0", "small.m3u8")
        (media / "master.m3u8").write_text(
            "#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=700000,RESOLUTION=320x180\nstream.m3u8\n"
            "#EXT-X-STREAM-INF:BANDWIDTH=350000,RESOLUTION=160x90\nsmall.m3u8\n", encoding="ascii")
        convert("-i", "fixture.mp4", "-c", "copy", "-f", "dash", "-seg_duration", "0.5", "stream.mpd")

        for endpoint, outputs in (("master.m3u8", ("mp4", "mp3")), ("stream.mpd", ("mkv", "m4a"))):
            status, inspect = self.api("/media/inspect", {"url": self.url + "/media/" + endpoint})
            self.assertEqual(status, 202)
            def inspected():
                _, item = self.api(f"/media/inspect/{inspect['id']}")
                return item if item["status"] != "pending" else None
            info = self.wait_for(inspected)
            self.assertEqual(info["status"], "ready", info)
            # Second inspection of the same URL must hit the in-memory cache immediately.
            cached_status, cached = self.api("/media/inspect", {"url": self.url + "/media/" + endpoint})
            self.assertEqual(cached_status, 202)
            self.assertEqual(cached["status"], "ready", cached)
            self.assertEqual(cached["id"], inspect["id"])
            self.assertEqual(cached["media"]["title"], info["media"]["title"])
            options = {}
            for option in info["media"]["options"]:
                options.setdefault(option["container"], option)
            self.assertEqual(set(options), {"mp4", "mkv", "mp3", "m4a"})
            if endpoint == "master.m3u8":
                self.assertEqual({item["height"] for item in info["media"]["options"] if item["container"] == "mp4"},
                                 {90, 180})
            for container in outputs:
                status, job = self.api("/media/downloads", {
                    "inspectionId": inspect["id"], "optionId": options[container]["id"],
                })
                self.assertEqual(status, 202)
                done = self.state_of(f"/downloads/{job['id']}", "completed")
                self.assertTrue(Path(done["outputPath"]).is_file())
                self.assertEqual(Path(done["outputPath"]).suffix, "." + container)
                maps = ["-map", "0:a:0"]
                if container in ("mp4", "mkv"):
                    maps += ["-map", "0:v:0"]
                convert("-i", done["outputPath"], *maps, "-f", "null", "-")


if __name__ == "__main__":
    unittest.main(verbosity=2)
