"""Run from the repository root with Python 3.11+ or use the bundled Windows assistant."""

if __name__ == "__main__":
    from multiprocessing import freeze_support

    freeze_support()
    from desktop.server import main

    main()
