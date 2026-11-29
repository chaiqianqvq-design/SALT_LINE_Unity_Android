"""Build the Baota deployment ZIP without modifying the running server."""
import argparse
from pathlib import Path
from zipfile import ZipFile,ZIP_DEFLATED


def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('--base-deployment', type=Path)
    parser.add_argument('--output', required=True, type=Path)
    args=parser.parse_args()
    repo=Path(__file__).resolve().parents[2]
    # __file__ is repo/Tools/AndroidNetwork/package_deployment.py.
    files={}
    for name in ('compose.yaml','room-node.toml','deploy.sh','baota.sh','baota_install.py',
                 'baota-gameapi.conf','Caddyfile','check_network.py','README.md'):
        files[name]=repo/'Deployment'/name
    for name in ('server.mjs','punch.mjs','tests.mjs','package.json','client-config.json'):
        path=repo/'Coordinator'/name
        if not path.is_file() and args.base_deployment:
            path=args.base_deployment/'Coordinator'/name
        if not path.is_file():
            raise RuntimeError('Missing deployment source: Coordinator/'+name)
        files['Coordinator/'+name]=path
    args.output.parent.mkdir(parents=True,exist_ok=True)
    with ZipFile(args.output,'w',ZIP_DEFLATED) as z:
        for name,path in files.items():
            z.write(path,'SaltLine-GameAPI-Baota/'+name)
    print(args.output,args.output.stat().st_size,'bytes')


if __name__=='__main__':
    main()
