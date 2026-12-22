import sys, time
from PIL import ImageGrab
time.sleep(1)
im = ImageGrab.grab()
im.save(sys.argv[1])
print('SHOT', sys.argv[1], im.size)
