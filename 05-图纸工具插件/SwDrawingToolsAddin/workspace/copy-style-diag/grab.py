import sys
from PIL import ImageGrab
ImageGrab.grab().save(sys.argv[1])
print('saved', sys.argv[1])
