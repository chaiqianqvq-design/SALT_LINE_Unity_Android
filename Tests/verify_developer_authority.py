#!/usr/bin/env python3
"""Check the public identity and optionally exercise challenge proof with a private fixture."""
import argparse,base64,json
from pathlib import Path
from cryptography.exceptions import InvalidSignature
from cryptography.hazmat.primitives.asymmetric import rsa,padding
from cryptography.hazmat.primitives import hashes

parser=argparse.ArgumentParser()
parser.add_argument('--private',type=Path)
args=parser.parse_args()
root=Path(__file__).resolve().parents[1]
authority=json.loads((root/'Assets/Resources/DeveloperAuthority.json').read_text())
assert set(authority)=={'modulus','exponent'},'Private parameters must never be embedded in the project'
def number(data,key):return int.from_bytes(base64.b64decode(data[key],validate=True),'big')
public=rsa.RSAPublicNumbers(number(authority,'exponent'),number(authority,'modulus')).public_key()
assert public.key_size==2048
if args.private:
    data=json.loads(args.private.read_text())
    private=rsa.RSAPrivateNumbers(*(number(data,k) for k in ['p','q','d','dp','dq','inverseQ']),
        rsa.RSAPublicNumbers(number(data,'exponent'),number(data,'modulus'))).private_key()
    assert private.public_key().public_numbers()==public.public_numbers()
    payload=b'saltline-developer|7|challenge-A'
    signature=private.sign(payload,padding.PKCS1v15(),hashes.SHA256())
    public.verify(signature,payload,padding.PKCS1v15(),hashes.SHA256())
    for altered in [b'saltline-developer|8|challenge-A',b'saltline-developer|7|challenge-B']:
        try:public.verify(signature,altered,padding.PKCS1v15(),hashes.SHA256())
        except InvalidSignature:pass
        else:raise AssertionError('A proof was accepted for another owner or room challenge')
print('PASS: public-only authority; signed proof identity/challenge checks passed where a private fixture was supplied')
