import importlib.util
import tempfile
import unittest
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location("documentation_links", ROOT / "scripts/ci/check-documentation.py")
MODULE = importlib.util.module_from_spec(SPEC)
assert SPEC.loader is not None
SPEC.loader.exec_module(MODULE)


class DocumentationLinkTests(unittest.TestCase):
    def test_missing_links_and_repository_escape_are_reported(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            (root / "README.md").write_text("[missing](missing.md)\n[escape](../outside.md)\n", encoding="utf-8")
            self.assertEqual(2, len(MODULE.validate_links(root)))

    def test_external_links_and_code_examples_are_not_checked_as_files(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            fence = chr(96) * 3
            (root / "README.md").write_text("[web](https://example.com)\n" + fence + "md\n[example](absent.md)\n" + fence + "\n", encoding="utf-8")
            self.assertEqual([], MODULE.validate_links(root))

    def test_local_files_and_fragments_are_valid(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            (root / "target.md").write_text("# Target\n", encoding="utf-8")
            (root / "README.md").write_text("[target](target.md#target)\n[here](#top)\n", encoding="utf-8")
            self.assertEqual([], MODULE.validate_links(root))


if __name__ == "__main__":
    unittest.main()
