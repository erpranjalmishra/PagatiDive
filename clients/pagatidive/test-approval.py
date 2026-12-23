"""Offline test of the UI decision channel. No client, input or screen access."""
import asyncio
import io
import os
import sys
from contextlib import redirect_stdout
from pathlib import Path
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "src"))
from freefall.server.session import Session


async def main():
    key = "01" * 16
    with patch.dict(os.environ, {"PAGATIDIVE_UI": "1"}):
        for response, expected in [
            ("allow:" + key + "\n", True),
            ("allow:other\n", False),
            ("deny:" + key + "\n", False),
            ("", False),
        ]:
            output = io.StringIO()
            with patch.object(sys, "stdin", io.StringIO(response)), redirect_stdout(output):
                result = await Session.request(None, key, "confirm.request", 1, summary="Test command")
            assert result is expected
            assert output.getvalue().startswith("PDASK:" + key + ":")
    print("PASS: exact approval, wrong decision ID, denial and closed pipe")


if __name__ == "__main__":
    asyncio.run(main())
