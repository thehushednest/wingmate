"""Starts Wingmate from its full path, for AIs that do not pass PYTHONPATH on to their tools."""
import os, runpy, sys
root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path[0] = root; os.environ["PYTHONPATH"] = root
runpy.run_module("wingmate", run_name="__main__", alter_sys=True)
