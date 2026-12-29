# Makes the small check that lets the program recognise the owner's original password: python3 tools/owner_key.py FILE < password
# Only 20 bits of a slow hash are kept, so the file does not give the password away. The file never goes into the repository.
import base64, hashlib, os, sys
pw = sys.stdin.readline().strip(); salt = os.urandom(16); n = 1000000
h = hashlib.pbkdf2_hmac('sha1', pw.encode(), salt, n, 4)
open(sys.argv[1], 'w').write(f"{base64.b64encode(salt).decode()}|{n}|{int.from_bytes(h[:3], 'big') >> 4}")
