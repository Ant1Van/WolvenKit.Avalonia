"""Compatibility entry point for the original full build and historical verification."""
from wolvenkit import main


if __name__ == "__main__":
    raise SystemExit(main(legacy=True))
