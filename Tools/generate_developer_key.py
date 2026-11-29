#!/usr/bin/env python3
import argparse,base64,json,os
from pathlib import Path
from cryptography.hazmat.primitives.asymmetric import rsa

def generate(public_path,private_path):
    if public_path.exists() or private_path.exists():
        raise SystemExit('Refusing to replace an existing developer identity')
    key=rsa.generate_private_key(public_exponent=65537,key_size=2048).private_numbers()
    def encoded(number,size):return base64.b64encode(number.to_bytes(size,'big')).decode('ascii')
    public={'modulus':encoded(key.public_numbers.n,256),'exponent':encoded(key.public_numbers.e,3)}
    private=dict(public,d=encoded(key.d,256),p=encoded(key.p,128),q=encoded(key.q,128),
        dp=encoded(key.dmp1,128),dq=encoded(key.dmq1,128),inverseQ=encoded(key.iqmp,128))
    private_path.parent.mkdir(parents=True,exist_ok=True)
    os.chmod(private_path.parent,0o700)
    with open(private_path,'x',encoding='utf-8') as stream:json.dump(private,stream,separators=(',',':'))
    os.chmod(private_path,0o600)
    public_path.parent.mkdir(parents=True,exist_ok=True)
    public_path.write_text(json.dumps(public,separators=(',',':')))

if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('--public',type=Path,required=True)
    parser.add_argument('--private',type=Path,required=True)
    args=parser.parse_args();generate(args.public,args.private)
    print('Developer identity created; private material was not printed')
