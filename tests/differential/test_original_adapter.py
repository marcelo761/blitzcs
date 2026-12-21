"""Adapter unit tests; subprocess doubles are not original Blitz3D evidence."""
import json
import os
import subprocess
import tempfile
import unittest
from pathlib import Path
from unittest.mock import Mock, patch

from tools.original_blitz3d_adapter import AdapterError, instrument, capture, stage_project, main, is_native_windows


class OriginalAdapterTests(unittest.TestCase):
    def test_instrumentation_preserves_expressions_strings_comments_and_inline_flow(self):
        result = instrument('If Touch() Then Print "Print:End" ; Print 9\nPrint -2^2\nEnd Function\n', 'Z:\\out.txt', 'Z:\\done.txt')
        self.assertIn('If Touch() Then WriteLine BlitzCSCaptureFile, "Print:End" ; Print 9', result)
        self.assertIn('WriteLine BlitzCSCaptureFile, -2^2', result)
        self.assertIn('End Function', result)

    def test_explicit_end_and_empty_print_have_capture_equivalents(self):
        result = instrument('Print\nIf 1 Then End\n', 'Z:\\out.txt', 'Z:\\done.txt')
        self.assertIn('WriteLine BlitzCSCaptureFile, ""\n', result)
        self.assertIn('If 1 Then BlitzCSCaptureFinish():End', result)

    def test_literal_block_markers_and_empty_print_before_else(self):
        result = instrument('Print "/* Print End */"\nIf 0 Then Print Else Print "ok"', 'out', 'done')
        self.assertIn('WriteLine BlitzCSCaptureFile, "/* Print End */"', result)
        self.assertIn('Then WriteLine BlitzCSCaptureFile, "" Else WriteLine BlitzCSCaptureFile, "ok"', result)

    def test_unsupported_includes_and_capture_name_collisions_fail_closed(self):
        for source in ['Include "other.bb"', 'Global blitzcscapturefile=1', 'Dialect "modern"', '/* comment */']:
            with self.assertRaises(AdapterError):
                instrument(source, 'out', 'done')

    def test_project_instrumentation_keeps_include_tree_and_wraps_each_source(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            (root / 'sub').mkdir()
            main = root / 'main.bb'
            child = root / 'sub' / 'child.bb'
            main.write_text('Print 1\nInclude "sub/child.bb"\nPrint 3\n')
            child.write_text('Print 2\n')
            staged_root, hashes = stage_project(main, root / 'stage')
            staged_main = staged_root.read_text()
            staged_child = (root / 'stage' / 'sub' / 'child.bb').read_text()
            self.assertIn('Include "BlitzCSCaptureHelper.bb"', staged_main)
            self.assertIn('Include "sub/child.bb"', staged_main)
            self.assertIn('WriteLine BlitzCSCaptureFile, 1', staged_main)
            self.assertIn('WriteLine BlitzCSCaptureFile, 2', staged_child)
            self.assertEqual({'main.bb', 'sub/child.bb'}, set(hashes))

    def test_stage_project_retains_cycle_and_duplicate_include_edges(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            main = root / 'main.bb'
            child = root / 'child.bb'
            main.write_text('Include "child.bb"\nInclude "child.bb"\n')
            child.write_text('Include "main.bb"\nPrint 42\n')
            staged, hashes = stage_project(main, root / 'stage')
            self.assertIn('Include "child.bb"', staged.read_text())
            staged_child = (root / 'stage' / 'child.bb').read_text()
            self.assertIn('Include "main.bb"', staged_child)
            self.assertEqual({'main.bb', 'child.bb'}, set(hashes))

    def test_missing_include_is_left_for_the_original_compiler_to_diagnose(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            main = root / 'main.bb'
            main.write_text('Include "missing.bb"\n')
            staged, hashes = stage_project(main, root / 'stage')
            self.assertIn('Include "missing.bb"', staged.read_text())
            self.assertEqual({'main.bb'}, set(hashes))

    def test_included_function_body_does_not_get_root_completion_brackets(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            main = root / 'main.bb'
            child = root / 'child.bb'
            main.write_text('Function Value%()\nInclude "child.bb"\nReturn 42\nEnd Function\nPrint Value()\n')
            child.write_text('Print 7\n')
            staged, _ = stage_project(main, root / 'stage')
            staged_child = (root / 'stage' / 'child.bb').read_text()
            self.assertIn('WriteLine BlitzCSCaptureFile, 7', staged_child)
            self.assertIn('Return 42', staged.read_text())
            self.assertNotIn('BlitzCSCaptureDepth', staged_child)

    def test_compile_error_requires_original_source_diagnostic(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source = root / 'input.bb'
            source.write_text('Exit\n')
            config = dict(home=root, wine='wine', prefix=root, display=':99', timeout=1)
            failed = Mock(returncode=255, stdout='"input.bb":2:1:2:1:Exit without loop\n', stderr='')
            result = capture(source, **config, runner=Mock(return_value=failed))
            self.assertEqual('compile_error', result['phase'])
            with self.assertRaises(AdapterError):
                capture(source, **config, runner=Mock(return_value=Mock(returncode=255, stdout='Unable to open runtime.dll\n', stderr='')))

    def test_timeout_is_infrastructure_failure_not_original_runtime_error(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source = root / 'input.bb'
            source.write_text('Print 1\n')
            runner = Mock(side_effect=subprocess.TimeoutExpired(['wine'], 1))
            with self.assertRaises(AdapterError):
                capture(source, home=root, wine='wine', prefix=root, display=':99', timeout=1, runner=runner)

    def test_compile_timeout_is_recorded_before_adapter_error(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source = root / 'input.bb'
            source.write_text('Print 1\n')
            evidence_dir = root / 'evidence'
            timeout_error = subprocess.TimeoutExpired(
                ['wine', 'blitzcc.exe'], 2.5,
                output=b'compile output so far', stderr=b'compile error so far',
            )
            runner = Mock(side_effect=timeout_error)
            with patch.dict(os.environ, {'BLITZ3D_EVIDENCE_DIR': str(evidence_dir)}):
                with self.assertRaises(AdapterError):
                    capture(source, home=root, wine='wine', prefix=root, display=':99',
                            timeout=2.5, runner=runner)

            record = json.loads((evidence_dir / 'input.json').read_text())['processes'][0]
            self.assertEqual('compile', record['stage'])
            self.assertEqual(runner.call_args.args[0], record['command'])
            self.assertEqual(2.5, record['timeout_seconds'])
            self.assertTrue(record['timed_out'])
            self.assertEqual('compile output so far', record['stdout'])
            self.assertEqual('compile error so far', record['stderr'])

    def test_run_timeout_is_recorded_with_partial_streams_and_remains_adapter_error(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source = root / 'input.bb'
            source.write_text('Print 1\n')
            evidence_dir = root / 'evidence'
            commands = []

            def fake_process(command, **kwargs):
                commands.append(command)
                if '-o' in command:
                    program = Path(command[command.index('-o') + 1][2:].replace('\\', '/'))
                    program.touch()
                    return Mock(returncode=0, stdout='', stderr='')
                raise subprocess.TimeoutExpired(
                    command, kwargs['timeout'],
                    output=b'run output so far', stderr=b'run error so far',
                )

            with patch.dict(os.environ, {'BLITZ3D_EVIDENCE_DIR': str(evidence_dir)}):
                with self.assertRaises(AdapterError):
                    capture(source, home=root, wine='wine', prefix=root, display=':99',
                            timeout=3, runner=fake_process)

            records = json.loads((evidence_dir / 'input.json').read_text())['processes']
            self.assertEqual(['compile', 'run'], [record['stage'] for record in records])
            record = records[-1]
            self.assertEqual(commands[-1], record['command'])
            self.assertEqual(3, record['timeout_seconds'])
            self.assertTrue(record['timed_out'])
            self.assertEqual('run output so far', record['stdout'])
            self.assertEqual('run error so far', record['stderr'])

    def test_native_runtime_diagnostic_preserves_actual_zero_exit_status(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source = root / 'input.bb'
            source.write_text('Print 1\n')
            def fake_process(command, **kwargs):
                if '-o' in command:
                    program = Path(command[command.index('-o') + 1][2:].replace('\\', '/'))
                    program.touch()
                    (program.parent / 'stdout.txt').write_bytes(b'before\r\n')
                    return Mock(returncode=0, stdout='', stderr='')
                return Mock(returncode=0, stdout='', stderr='0042:trace:msgbox:MSGBOX_OnInit L"Array index out of bounds"\n')
            actual = capture(source, home=root, wine='wine', prefix=root, display=':99', timeout=1, runner=fake_process)
            self.assertEqual({'phase': 'runtime_error', 'stdout': 'before\n', 'exit_code': 0}, actual)

    def test_abnormal_exit_evidence_preserves_instrumented_stdout_and_completion_files(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source = root / 'input.bb'
            source.write_text('Print 1\n')
            evidence_dir = root / 'evidence'
            capture_paths = []

            def record_capture_paths(text, output_path, completion_path):
                capture_paths[:] = [output_path, completion_path]
                return instrument(text, output_path, completion_path)

            def fake_process(command, **kwargs):
                if '-o' in command:
                    Path(command[command.index('-o') + 1][2:].replace('\\', '/')).touch()
                    return Mock(returncode=0, stdout='', stderr='')
                output_path, completion_path = [Path(path[2:].replace('\\', '/')) for path in capture_paths]
                output_path.write_bytes(b'1\r\n')
                completion_path.write_bytes(b'complete\r\n')
                return Mock(returncode=-11, stdout='', stderr='')

            with patch.dict(os.environ, {'BLITZ3D_EVIDENCE_DIR': str(evidence_dir)}):
                with patch('tools.original_blitz3d_adapter.instrument', side_effect=record_capture_paths):
                    with self.assertRaises(AdapterError):
                        capture(source, home=root, wine='wine', prefix=root, display=':99',
                                timeout=1, runner=fake_process)

            evidence = json.loads((evidence_dir / 'input.json').read_text())
            self.assertEqual({'exists': True, 'size_bytes': 3, 'text': '1\r\n', 'hex': '310d0a'},
                             evidence['instrumented_stdout_file'])
            self.assertEqual({'exists': True, 'size_bytes': 10, 'text': 'complete\r\n',
                              'hex': '636f6d706c6574650d0a'}, evidence['completion_marker_file'])

    def test_native_windows_capture_uses_blitzpath_without_wine(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source = root / 'input.bb'
            source.write_text('Print 42\n')
            seen = []

            def fake_process(command, **kwargs):
                seen.append((command, kwargs['env']))
                if '-o' in command:
                    program = Path(command[command.index('-o') + 1])
                    program.touch()
                    return Mock(returncode=0, stdout='', stderr='')
                # WriteLine output and completion marker are next to program.exe
                work = Path(command[0]).parent
                (work / 'stdout.txt').write_bytes(b'42\r\n')
                (work / 'complete.txt').write_bytes(b'complete\r\n')
                return Mock(returncode=0, stdout='', stderr='')

            result = capture(source, home=root, timeout=1, runner=fake_process, native=True)
            self.assertEqual({'phase': 'run', 'stdout': '42\n', 'exit_code': 0}, result)
            self.assertEqual(str(root / 'bin' / 'blitzcc.exe'), seen[0][0][0])
            self.assertEqual(str(root.resolve()), seen[0][1]['blitzpath'])
            self.assertNotIn('WINEPREFIX', seen[0][1])

    def test_native_windows_runtime_dialog_and_ntstatus_are_classified(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source = root / 'input.bb'
            source.write_text('Print 1\n')

            def dialog_runner(command, **kwargs):
                if '-o' in command:
                    Path(command[command.index('-o') + 1]).touch()
                    return Mock(returncode=0, stdout='', stderr='')
                return Mock(returncode=0, stdout='', stderr='blitz3d:msgbox:"Out of data"\n')

            self.assertEqual(
                {'phase': 'runtime_error', 'stdout': '', 'exit_code': 0},
                capture(source, home=root, timeout=1, runner=dialog_runner, native=True),
            )

            def divzero_runner(command, **kwargs):
                if '-o' in command:
                    Path(command[command.index('-o') + 1]).touch()
                    return Mock(returncode=0, stdout='', stderr='')
                return Mock(returncode=0xC0000094, stdout='', stderr='')

            self.assertEqual(
                {'phase': 'runtime_error', 'stdout': '', 'exit_code': 0xC0000094},
                capture(source, home=root, timeout=1, runner=divzero_runner, native=True),
            )

            def unknown_dialog_runner(command, **kwargs):
                if '-o' in command:
                    Path(command[command.index('-o') + 1]).touch()
                    return Mock(returncode=0, stdout='', stderr='')
                return Mock(returncode=0, stdout='', stderr='blitz3d:msgbox:"UNKNOWN:Unable to init"\n')

            with self.assertRaises(AdapterError):
                capture(source, home=root, timeout=1, runner=unknown_dialog_runner, native=True)

    def test_native_mode_selection_and_main_env_requirements(self):
        with patch('tools.original_blitz3d_adapter.sys.platform', 'win32'), \
             patch.dict(os.environ, {'BLITZ3D_HOME': 'C:\\Blitz3D'}, clear=True):
            self.assertTrue(is_native_windows())
            with patch('tools.original_blitz3d_adapter.capture', return_value={'phase': 'run', 'stdout': '', 'exit_code': 0}) as cap, \
                 patch('builtins.print'):
                self.assertEqual(0, main(['foo.bb']))
                self.assertTrue(cap.call_args.kwargs['native'])
        with patch('tools.original_blitz3d_adapter.sys.platform', 'win32'), \
             patch.dict(os.environ, {'BLITZ3D_HOME': 'C:\\Blitz3D', 'BLITZ3D_WINE': 'wine'}, clear=True):
            self.assertFalse(is_native_windows())
            self.assertEqual(2, main(['foo.bb']))
        with patch('tools.original_blitz3d_adapter.sys.platform', 'linux'), \
             patch.dict(os.environ, {'BLITZ3D_HOME': '/opt/b3d'}, clear=True):
            self.assertFalse(is_native_windows())
            self.assertEqual(2, main(['foo.bb']))

    def test_empty_filename_compile_diagnostic_is_accepted(self):
        with tempfile.TemporaryDirectory() as directory:
            source = Path(directory) / 'data.bb'
            source.write_text('Local x=1\nData x\n', encoding='ascii')

            def fake_runner(command, **_kwargs):
                return subprocess.CompletedProcess(
                    command, 0xFFFFFFFF,
                    '"":65536:65536:65536:65536:Data expression must be constant\r\n', '')

            result = capture(source, home=Path(directory), timeout=5, runner=fake_runner, native=True)
            self.assertEqual({'phase': 'compile_error', 'stdout': '', 'exit_code': 0xFFFFFFFF}, result)

    def test_blitz_array_bounds_dialog_is_classified_as_runtime_error(self):
        with tempfile.TemporaryDirectory() as directory:
            source = Path(directory) / 'vec.bb'
            source.write_text('Local v[2]\nPrint v[3]\n', encoding='ascii')

            def fake_runner(command, **_kwargs):
                if command[0].endswith('blitzcc.exe'):
                    Path(command[command.index('-o') + 1]).write_bytes(b'stub')
                    return subprocess.CompletedProcess(command, 0, '', '')
                return subprocess.CompletedProcess(
                    command, 0, '', 'blitz3d:msgbox:"Blitz array index out of bounds"\n')

            result = capture(source, home=Path(directory), timeout=5, runner=fake_runner, native=True)
            self.assertEqual({'phase': 'runtime_error', 'stdout': '', 'exit_code': 0}, result)

    def test_cp1252_undefined_bytes_roundtrip_losslessly(self):
        with tempfile.TemporaryDirectory() as directory:
            source = Path(directory) / 'bytes.bb'
            raw = b'Print "\x81\x8d\x8f\x90\x9d"\r\n'
            source.write_bytes(raw)
            written = []

            def fake_runner(command, **_kwargs):
                if command[0].endswith('blitzcc.exe'):
                    written.append(Path(command[-1]).read_bytes())
                    Path(command[command.index('-o') + 1]).write_bytes(b'stub')
                    return subprocess.CompletedProcess(command, 0, '', '')
                out_dir = Path(command[0]).parent
                (out_dir / 'stdout.txt').write_bytes(b'\x81\x8d\x8f\x90\x9d\r\n')
                (out_dir / 'complete.txt').write_bytes(b'complete\r\n')
                return subprocess.CompletedProcess(command, 0, '', '')

            result = capture(source, home=Path(directory), timeout=5, runner=fake_runner, native=True)
            self.assertIn(b'\x81\x8d\x8f\x90\x9d', written[0])
            self.assertEqual({'phase': 'run', 'stdout': '\x81\x8d\x8f\x90\x9d\n', 'exit_code': 0}, result)


if __name__ == '__main__':
    unittest.main()
