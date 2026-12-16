# -*- coding: utf-8 -*-
"""冷启动 AutoCAD，只读打开目标 DWG（不调用 SendCommand）。"""
import os, sys, time
sys.stdout.reconfigure(encoding="utf-8")
PROJECT_DIR = r"D:\AI\MCP\CADCtrl-MCP"
if PROJECT_DIR not in sys.path:
    sys.path.insert(0, PROJECT_DIR)
from cadctrl.controller import CADController
from cadctrl.logging_setup import setup_logging

setup_logging()
DWG = r"C:\Users\yujia\Desktop\SW-Tpl-Test\CJ03000218滑座_20261216-125231.dwg"
c = CADController()
ex = c.executor


def run():
    if not c.start_cad():
        return "start failed: " + str(c.last_connect_error)
    if not c.open_drawing(DWG, read_only=True):
        return "open failed: " + str(c.last_error)
    return "opened:" + str(c._safe_attr(c.doc, "Name", ""))


print(ex.submit(run))
time.sleep(2)
