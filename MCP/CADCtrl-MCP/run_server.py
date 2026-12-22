"""MCP 客户端配置用的启动器：保证包可导入后调用 server.main()。"""

import os
import sys

PROJECT_DIR = os.path.dirname(os.path.abspath(__file__))
if PROJECT_DIR not in sys.path:
    sys.path.insert(0, PROJECT_DIR)

from cadctrl.server import main  # noqa: E402

if __name__ == "__main__":
    main()
