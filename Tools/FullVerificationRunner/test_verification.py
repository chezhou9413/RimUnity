import json
import tempfile
import unittest
from pathlib import Path

import compare
import report


class VerificationTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)

    def test_current_runs_and_missing_frames(self):
        for run in ("C1", "C2"):
            p = self.root / run
            (p / "shots").mkdir(parents=True)
            (p / "done").touch()
        runs = compare.select_runs(self.root, [])
        self.assertEqual(runs, ["C1", "C2"])
        with self.assertRaisesRegex(ValueError, "No frames"):
            compare.frame_keys(self.root, runs)
        keys = ["Line015-off", "Line015-on"]
        for run in runs:
            p = self.root / run
            for key in keys:
                (p / "shots" / (key + ".png")).touch()
                (p / (key + ".json")).touch()
                (p / (key + ".meta.json")).touch()
        self.assertEqual(compare.frame_keys(self.root, runs), keys)
        for run in runs:
            (self.root / run / "shots/Line015-on.png").unlink()
            with self.assertRaisesRegex(ValueError, "missing frames"):
                compare.frame_keys(self.root, runs)

    def test_board_and_incomplete_ranges_do_not_consume_inputs(self):
        shared = dict(mat={"name": "Material#1"}, layer=0)
        board = dict(shared, indices=6, vertices=4, bounds=dict(size=[58, 0, 36], center=[0, 0, 0]))
        frame = dict(
            uploads=[dict(shared, cell=1, indices=6), dict(shared, cell=2, indices=12)],
            draws=[board, dict(shared, vertices=8, indices=9), dict(shared, vertices=12, indices=18)],
        )
        self.assertEqual(compare.join_draws(frame, "Line"), {1: {2}, 2: {2}})
        frame["draws"].pop()
        with self.assertRaisesRegex(ValueError, "unmatched upload"):
            compare.join_draws(frame, "Line")

    def test_historical_identity_is_pinned_to_capture(self):
        for label, folder in (("A", "Round1-06aa/A"), ("B", "Round5/B")):
            p = self.root / folder
            p.mkdir(parents=True)
            for name in ("RimUnity.Core", "RimUnity", "RimUnity.Spine"):
                (p / (name + ".dll")).write_bytes((label + name).encode())
        frozen = report.frozen_hashes(self.root)
        for run in ("A1", "B1", "A2"):
            p = self.root / run
            p.mkdir()
            hashes = frozen[run[0]]
            (p / "expected.json").write_text(json.dumps(hashes))
            data = dict(IsStandalone=True, ResourceRoot="pkg", Provider="test", Version="1",
                        rows=[dict(Key=name, sha=value) for name, value in hashes.items()])
            (p / "identity.json").write_text(json.dumps(data))
        original = report.O
        self.addCleanup(setattr, report, "O", original)
        report.O = self.root
        self.assertEqual(len(list(report.identity(self.root, frozen))), 3)
        (self.root / "B1/expected.json").write_text("{}")
        with self.assertRaisesRegex(ValueError, "differ from frozen B"):
            list(report.identity(self.root, frozen))


if __name__ == "__main__":
    unittest.main()
