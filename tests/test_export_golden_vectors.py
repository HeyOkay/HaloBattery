"""Synthetic regression probes: no production provider or real transport is run."""
import importlib.util
from pathlib import Path
import sys
import time
import unittest
from unittest.mock import Mock

exporter_path = Path(__file__).with_name("export_golden_vectors.py")
if not exporter_path.exists():
    exporter_path = Path(__file__).resolve().parents[1] / "tools" / "export_golden_vectors.py"
spec = importlib.util.spec_from_file_location("golden_exporter", exporter_path)
exporter = importlib.util.module_from_spec(spec)
spec.loader.exec_module(exporter)


class ExporterTests(unittest.TestCase):
    def capture(self, code, name="run", **namespace):
        root = Path(__file__).resolve().parent
        recorder = exporter.Recorder(root)
        namespace.setdefault("__name__", "synthetic_provider")
        exec(compile(code, str(root / "providers" / "probe.py"), "exec"), namespace)
        recorder.test_id = self.id()
        old_trace, old_profile = sys.gettrace(), sys.getprofile()
        try:
            sys.setprofile(recorder.profile)
            sys.settrace(recorder.trace)
            try:
                namespace[name]()
            except (OSError, ValueError):
                pass
        finally:
            sys.settrace(old_trace)
            sys.setprofile(old_profile)
        vectors = [v for vs in recorder.vectors.values() for v in vs]
        return recorder, vectors

    def test_finally_unwind_is_exception(self):
        _, vectors = self.capture("def run(x=1):\n try:\n  raise OSError('gone')\n finally:\n  x += 1\n")
        self.assertEqual(vectors[0]["expected"], {"raises": "OSError"})

    def test_ambiguous_finally_exception_is_rejected(self):
        recorder, vectors = self.capture("def run(x=1):\n try:\n  raise OSError('original')\n finally:\n  try:\n   raise ValueError('inner')\n  except ValueError:\n   pass\n")
        self.assertEqual(vectors, [])
        self.assertTrue(any("ambiguous exception" in reason for reason in recorder.reasons[self.id()]))

    def test_caught_exception_is_normal_return(self):
        _, vectors = self.capture("def run():\n try:\n  raise OSError('gone')\n except OSError:\n  return b'\\x00'\n")
        self.assertEqual(vectors[0]["expected"]["return"]["hex"], "00")

    def test_unsupported_mock_argument_rejects_vector(self):
        dev = Mock()
        dev.write.return_value = 1
        recorder, vectors = self.capture("def run():\n dev.write(opaque)\n return 42\n", dev=dev, opaque=object())
        self.assertEqual(vectors, [])
        self.assertTrue(recorder.rejected[self.id()]["run"])

    def test_clock_rejects_outer_but_retains_nested_parser_once(self):
        recorder, vectors = self.capture("def parse(data):\n return data[0]\ndef run():\n time.monotonic()\n for _ in range(3):\n  parse(b'\\x80')\n return 42\n", time=time)
        self.assertEqual(len(vectors), 1)
        self.assertEqual(vectors[0]["callable"], "parse")
        self.assertEqual(vectors[0]["expected"], {"return": 128})
        self.assertIn("run", recorder.rejected[self.id()])

    def test_event_limit_rejects_without_accumulation(self):
        dev = Mock()
        dev.read.return_value = []
        recorder, vectors = self.capture("def run():\n for _ in range(600):\n  dev.read(64)\n return 42\n", dev=dev)
        self.assertEqual(vectors, [])
        self.assertIn("transport event limit exceeded", recorder.reasons[self.id()])
        self.assertEqual(recorder.events, {})

    def test_transport_exception_is_recorded(self):
        dev = Mock()
        dev.read.side_effect = OSError("gone")
        _, vectors = self.capture("def run():\n try:\n  dev.read(64)\n except OSError:\n  return 7\n", dev=dev)
        self.assertEqual(vectors[0]["transport"][0]["raises"], "OSError")
        self.assertEqual(vectors[0]["expected"], {"return": 7})

    def test_partial_calls_have_visible_reasons(self):
        recorder, vectors = self.capture("def parse(x):\n return x\ndef run():\n parse(2)\n time.time()\n return 9\n", time=time)
        self.assertEqual(len(vectors), 1)
        self.assertIn(self.id(), recorder.observed)
        self.assertIn(self.id(), recorder.rejected)

    def test_generator_yield_is_not_exported_as_return(self):
        recorder, vectors = self.capture("def gen():\n yield 4\ndef run():\n return list(gen())\n")
        self.assertEqual([v["callable"] for v in vectors], ["run"])
        self.assertIn("gen", recorder.rejected[self.id()])

    def test_thread_boundary_invalidates_scenario(self):
        import threading
        recorder, vectors = self.capture("def run():\n event.wait(0)\n return 3\n", event=threading.Event())
        self.assertEqual(vectors, [])
        self.assertIn(self.id(), recorder.hazards)

    def test_no_self_does_not_claim_purity(self):
        _, vectors = self.capture("def run():\n return 3\n")
        self.assertEqual(vectors[0]["replay"], "python-test-context")

    def test_byte_lists_preserve_type_and_invalid_bytes(self):
        self.assertEqual(exporter.encode([0, 128, 255]),
                         {"hex": "00 80 ff", "length": 3, "python_type": "list"})
        self.assertEqual(exporter.encode([256, -1, True]), [256, -1, True])
        self.assertEqual(exporter.encode([]), [])

    def test_unordered_source_cannot_freeze_arbitrary_list_order(self):
        recorder, vectors = self.capture("def paths(values):\n return list(values)\ndef run():\n return paths({'a', 'b'})\n")
        self.assertIn("paths", recorder.rejected[self.id()])
        self.assertTrue(all(v["callable"] != "paths" for v in vectors))

    def test_stat_tuple_is_not_an_ordinary_tuple(self):
        import os
        value = os.stat_result([0] * 10)
        with self.assertRaises(exporter.UnsupportedValue):
            exporter.encode(value)

    def test_rendered_document_is_valid_and_compact(self):
        import json
        document = {"schema_version": 1, "provider": "probe", "vectors": [{"value": 4}]}
        rendered = exporter.render_document(document)
        self.assertEqual(json.loads(rendered), document)
        self.assertTrue(rendered.endswith("\n"))

    def test_check_rejects_crlf_byte_difference(self):
        from contextlib import redirect_stderr
        import io
        import tempfile
        from unittest.mock import patch

        generated = {"index.json": {"schema_version": 1}}
        with tempfile.TemporaryDirectory(prefix="halo_golden_check_") as directory:
            path = Path(directory)
            content = exporter.render_document(generated["index.json"])
            (path / "index.json").write_bytes(content.replace("\n", "\r\n").encode("utf-8"))
            argv = ["export_golden_vectors.py", "--output", directory, "--check"]
            with patch.object(sys, "argv", argv), patch.object(exporter, "extract", return_value=generated):
                with redirect_stderr(io.StringIO()) as errors:
                    self.assertEqual(exporter.main(), 1)
            self.assertIn("index.json", errors.getvalue())


if __name__ == "__main__":
    unittest.main()
