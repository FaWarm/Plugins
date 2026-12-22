# -*- coding: utf-8 -*-
"""Dump every dimension/text annotation entity from a DWG via AutoCAD COM."""
import sys, json, io, math
import pythoncom
import win32com.client


def f(v, nd=3):
    try:
        return round(float(v), nd)
    except Exception:
        return None


def xyz(v, nd=3):
    try:
        return tuple(round(float(x), nd) for x in v)
    except Exception:
        return None


def prop(obj, name, default=None):
    try:
        return getattr(obj, name)
    except Exception:
        return default


def bbox(obj):
    try:
        mn, mx = obj.GetBoundingBox()
        return xyz(mn), xyz(mx)
    except Exception:
        return None, None


def dump_block(doc, name):
    result = {'name': name, 'children': []}
    try:
        block = doc.Blocks.Item(name)
    except Exception:
        return result
    for i in range(block.Count):
        try:
            c = block.Item(i)
            en = prop(c, 'EntityName', '?')
            row = {
                'idx': i,
                'type': en,
                'layer': prop(c, 'Layer', ''),
                'color': prop(c, 'Color', None),
            }
            for key in ('TextString', 'Rotation', 'Height', 'InsertionPoint', 'StartPoint', 'EndPoint', 'StyleName'):
                v = prop(c, key)
                if key in ('InsertionPoint', 'StartPoint', 'EndPoint'):
                    v = xyz(v)
                elif key == 'Rotation':
                    v = f(math.degrees(v), 2)
                elif key == 'Height':
                    v = f(v)
                if v is not None:
                    row[key] = v
            result['children'].append(row)
        except Exception:
            pass
    return result


def main():
    if len(sys.argv) < 3:
        print('usage: dump_dwg_dims.py <dwg> <out.json>')
        return 2
    dwg, out = sys.argv[1], sys.argv[2]
    pythoncom.CoInitialize()
    acad = win32com.client.Dispatch('AutoCAD.Application')
    acad.Visible = True
    doc = acad.Documents.Open(dwg)
    ms = doc.ModelSpace
    rows = []
    for i in range(ms.Count):
        e = ms.Item(i)
        try:
            en = e.EntityName
        except Exception:
            continue
        is_dim = 'Dimension' in en
        is_text = en in ('AcDbMText', 'AcDbText')
        if not (is_dim or is_text):
            continue
        mn, mx = bbox(e)
        row = {
            'idx': i,
            'handle': prop(e, 'Handle', ''),
            'type': en,
            'layer': prop(e, 'Layer', ''),
            'color': prop(e, 'Color', None),
            'style': prop(e, 'StyleName', ''),
            'bbox_min': mn,
            'bbox_max': mx,
        }
        if is_dim:
            for key in ('TextOverride', 'Measurement', 'TextHeight', 'TextRotation',
                        'TextPosition', 'TextMidpoint', 'InsertionPoint', 'BlockName'):
                v = prop(e, key)
                if key in ('Measurement', 'TextHeight', 'TextRotation'):
                    v = f(v)
                elif key in ('TextPosition', 'TextMidpoint', 'InsertionPoint'):
                    v = xyz(v)
                if v is not None:
                    row[key] = v
            bn = row.get('BlockName')
            if bn:
                row['block'] = dump_block(doc, bn)
        else:
            for key in ('TextString', 'Rotation', 'Height', 'InsertionPoint', 'AttachmentPoint'):
                v = prop(e, key)
                if key == 'Rotation':
                    v = f(math.degrees(v), 2)
                elif key == 'Height':
                    v = f(v)
                elif key == 'InsertionPoint':
                    v = xyz(v)
                if v is not None:
                    row[key] = v
        rows.append(row)
    with io.open(out, 'w', encoding='utf-8') as fp:
        json.dump({'dwg': dwg, 'count': len(rows), 'rows': rows}, fp, ensure_ascii=False, indent=2)
    print('DUMPED', dwg, 'annotations', len(rows), 'out', out)
    doc.Close(False)


if __name__ == '__main__':
    sys.exit(main())
