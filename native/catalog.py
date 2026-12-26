"""Pin only the exact installation payloads, independently of the ZIP's file list."""
from pathlib import Path
import hashlib,re
root=Path(__file__).resolve().parents[1]
slim=root/'ps4gpu'
items=[]
for did in ['9920','9922','9923','9924']:
    base=slim if did!='9924' else root/'Gladius'/did
    inf='ps4gpu.inf' if did!='9924' else 'ps4dod.inf'
    text=(base/inf).read_text()
    ids=set(re.findall(r'PCI\\VEN_1002&DEV_([0-9A-F]{4})',text))
    assert ids==({'9920','9922','9923'} if did!='9924' else {did}),ids
    payload=re.findall(r'^([\w.]+)\s*=',text.split('[SourceDisksFiles]')[1].split('[Manufacturer]')[0],re.M)
    for name in [inf]+payload:
        digest=hashlib.sha256((base/name).read_bytes()).hexdigest()
        items.append(f'{did} {name} {digest}')
(root/'src/payload.sha256').write_text('\n'.join(items)+'\n',encoding='ascii')
print(len(items),'install files pinned')
