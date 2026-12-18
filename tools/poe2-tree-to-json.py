import sys, json, re
src = open(sys.argv[1], encoding='utf-8').read()
i = 0
n = len(src)
def ws():
    global i
    while i < n:
        c = src[i]
        if c in ' \t\r\n': i += 1
        elif src.startswith('--', i):
            j = src.find('\n', i); i = n if j < 0 else j
        else: break
def parse_string():
    global i
    q = src[i]; i += 1; out = []
    while True:
        c = src[i]
        if c == '\\':
            d = src[i+1]
            out.append({'n':'\n','t':'\t','"':'"',"'":"'",'\\':'\\'}.get(d, d)); i += 2
        elif c == q: i += 1; return ''.join(out)
        else: out.append(c); i += 1
def parse_value():
    global i
    ws()
    c = src[i]
    if c == '{': return parse_table()
    if c in '"\'': return parse_string()
    m = re.compile(r'-?\d+(\.\d+)?([eE][-+]?\d+)?').match(src, i)
    if m:
        i = m.end(); t = m.group(0)
        return float(t) if ('.' in t or 'e' in t or 'E' in t) else int(t)
    m = re.compile(r'[A-Za-z_][A-Za-z0-9_]*').match(src, i)
    i = m.end(); w = m.group(0)
    return {'true': True, 'false': False, 'nil': None}.get(w, w)
def parse_table():
    global i
    i += 1  # {
    d = {}; arr = []; is_arr = True
    while True:
        ws()
        if src[i] == '}': i += 1; break
        if src[i] == '[':
            i += 1; k = parse_value(); ws(); assert src[i] == ']'; i += 1; ws(); assert src[i] == '='; i += 1
            v = parse_value(); d[k] = v; is_arr = False
        else:
            m = re.compile(r'([A-Za-z_][A-Za-z0-9_]*)\s*=').match(src, i)
            if m:
                i = m.end(); v = parse_value(); d[m.group(1)] = v; is_arr = False
            else:
                arr.append(parse_value())
        ws()
        if src[i] in ',;': i += 1
    if arr and not d: return arr
    if arr: d['_arr'] = arr
    return d
ws(); assert src.startswith('return', i); i += 6
tree = parse_value()
nodes = tree['nodes']; classes = tree['classes']
out = {'source': 'Path of Building Community (PoE2), MIT: passive tree ' + sys.argv[2] + ', from Path of Exile 2\'s game files', 'nodes': {}, 'classes': []}
for k, v in nodes.items():
    if not isinstance(v, dict) or 'skill' not in v: continue
    if v.get('isOnlyImage'): continue
    cs = v.get('connections') or []
    if isinstance(cs, dict): cs = [cs[x] for x in sorted(cs)]
    conns = [c['id'] if isinstance(c, dict) else c for c in cs]
    conns = [c for c in conns if isinstance(c, int)]
    flags = 0
    if v.get('isNotable'): flags |= 1
    if v.get('isKeystone'): flags |= 2
    if v.get('isJewelSocket'): flags |= 4
    if v.get('isAscendancyStart'): flags |= 8
    if v.get('classesStart'): flags |= 16
    stats = v.get('stats') or []
    if isinstance(stats, dict): stats = [stats[x] for x in sorted(stats)]
    out['nodes'][str(v['skill'])] = [v.get('name',''), '\n'.join(stats), flags, conns, v.get('ascendancyName',''), (v.get('classesStart') if isinstance(v.get('classesStart'), list) else list((v.get('classesStart') or {}).values()))]
for idx, c in sorted(classes.items()) if isinstance(classes, dict) else enumerate(classes):
    asc = c.get('ascendancies') or []
    if isinstance(asc, dict): asc = [asc[x] for x in sorted(asc)]
    out['classes'].append({'name': c.get('name'), 'index': idx, 'ascendancies': [[a.get('id'), a.get('internalId')] for a in asc]})
json.dump(out, sys.stdout, separators=(',', ':'))
