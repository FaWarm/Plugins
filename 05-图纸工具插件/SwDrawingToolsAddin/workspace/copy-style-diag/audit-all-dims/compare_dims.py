# -*- coding: utf-8 -*-
"""Compare every exported annotation with its pasted counterpart."""
import json, io, sys, re, collections, math

TOL_POS = 0.15
TOL_VAL = 0.02


def norm(s):
    s = s or ''
    s = s.replace('\\A0', '').replace('\\A1', '').replace('\\P', '')
    s = s.replace('%%c', 'Ø').replace('%%C', 'Ø')
    s = s.replace('<>', '')
    return re.sub(r'\s+', '', s)


def vec(v):
    return v if isinstance(v, list) and len(v) >= 2 else None


def dist(a, b):
    if not vec(a) or not vec(b):
        return 0.0 if a == b else 1e9
    return math.sqrt(sum((float(a[i]) - float(b[i])) ** 2 for i in range(min(len(a), len(b)))))


def center(b):
    mn, mx = b.get('bbox_min'), b.get('bbox_max')
    if not vec(mn) or not vec(mx):
        return None
    return [(mn[i] + mx[i]) / 2.0 for i in range(2)]


def bbox_key(b):
    c = center(b)
    return None if c is None else (round(c[0], 1), round(c[1], 1))


def key_of(r):
    return (r['type'], norm(r.get('TextOverride', r.get('TextString', ''))),
            round(float(r.get('Measurement', 0.0) or 0.0), 1), bbox_key(r))


def value_of(r):
    m = r.get('Measurement')
    return None if m is None else float(m)


def text_of(r):
    return r.get('TextOverride', r.get('TextString', ''))


def child_counts(r):
    b = r.get('block')
    if not b:
        return {}
    return collections.Counter(c.get('type', '?') for c in b.get('children', []))


def child_texts(r):
    b = r.get('block')
    if not b:
        return []
    out = []
    for c in b.get('children', []):
        t = c.get('TextString')
        if t:
            out.append((norm(t), c.get('Rotation', 0.0), c.get('InsertionPoint')))
    return out


def compare_rows(s, t):
    diffs = []
    def add(cat, detail):
        diffs.append((cat, detail))
    if s.get('type') != t.get('type'):
        add('TYPE', '%s -> %s' % (s.get('type'), t.get('type')))
    if norm(text_of(s)) != norm(text_of(t)):
        add('TEXT', '%r -> %r' % (text_of(s), text_of(t)))
    vs, vt = value_of(s), value_of(t)
    if (vs is None) != (vt is None) or (vs is not None and abs(vs - vt) > TOL_VAL):
        add('MEASUREMENT', '%s -> %s' % (vs, vt))
    for field in ('style', 'layer', 'color'):
        if s.get(field) != t.get(field):
            add(field.upper(), '%s -> %s' % (s.get(field), t.get(field)))
    for field in ('TextHeight', 'Height', 'TextRotation', 'Rotation'):
        a, b = s.get(field), t.get(field)
        if a is not None and b is not None and abs(float(a) - float(b)) > 0.05:
            add(field.upper(), '%s -> %s' % (a, b))
    for field in ('bbox_min', 'bbox_max', 'InsertionPoint', 'TextPosition', 'TextMidpoint'):
        a, b = s.get(field), t.get(field)
        if a is not None and b is not None and dist(a, b) > TOL_POS:
            add(field.upper(), '%s -> %s' % (a, b))
    cs, ct = child_counts(s), child_counts(t)
    if cs != ct:
        add('BLOCK_COUNTS', '%s -> %s' % (dict(cs), dict(ct)))
    ts, tt = child_texts(s), child_texts(t)
    if len(ts) != len(tt):
        add('BLOCK_TEXT_COUNT', '%d -> %d' % (len(ts), len(tt)))
    else:
        for a, b in zip(ts, tt):
            if a[0] != b[0] or abs(float(a[1] or 0) - float(b[1] or 0)) > 0.1 or dist(a[2], b[2]) > TOL_POS:
                add('BLOCK_TEXT', '%s -> %s' % (a, b))
                break
    return diffs


def main():
    base = sys.argv[1]
    src = json.load(io.open(base + r'\source-dims.json', encoding='utf-8'))['rows']
    tgt = json.load(io.open(base + r'\target-dims.json', encoding='utf-8'))['rows']
    buckets = collections.defaultdict(list)
    for r in tgt:
        buckets[key_of(r)].append(r)
    matched, unmatched = [], []
    diffs = []
    for s in src:
        k = key_of(s)
        pool = buckets.get(k, [])
        if not pool:
            unmatched.append(s)
            continue
        # nearest by bbox center
        c = center(s)
        best = min(pool, key=lambda r: dist(c, center(r)) if c and center(r) else 0)
        pool.remove(best)
        matched.append((s, best))
        d = compare_rows(s, best)
        if d:
            diffs.append((s, best, d))
    report = {
        'source_count': len(src), 'target_count': len(tgt),
        'matched': len(matched), 'unmatched_source': len(unmatched),
        'unmatched_target': sum(len(v) for v in buckets.values()),
        'diff_count': len(diffs),
        'diff_categories': collections.Counter(cat for _, _, ds in diffs for cat, _ in ds),
        'unmatched_samples': [{'type': r['type'], 'text': text_of(r), 'bbox': bbox_key(r)} for r in unmatched[:20]],
        'diff_samples': [
            {'type': s['type'], 'text': text_of(s), 'bbox': bbox_key(s),
             'diffs': ds, 'target_text': text_of(t), 'target_bbox': bbox_key(t)}
            for s, t, ds in diffs[:50]
        ]
    }
    out = base + r'\compare-report.json'
    with io.open(out, 'w', encoding='utf-8') as fp:
        json.dump(report, fp, ensure_ascii=False, indent=2)
    print('SOURCE', len(src), 'TARGET', len(tgt), 'MATCHED', len(matched))
    print('UNMATCHED_SRC', len(unmatched), 'UNMATCHED_TGT', report['unmatched_target'])
    print('DIFFS', len(diffs), dict(report['diff_categories']))
    print('OUT', out)


if __name__ == '__main__':
    main()
