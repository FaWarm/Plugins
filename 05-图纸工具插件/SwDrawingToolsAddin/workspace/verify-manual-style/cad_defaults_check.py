# -*- coding: utf-8 -*-
import sys, os
import win32com.client as w

path = os.path.abspath(sys.argv[1])
app = w.GetActiveObject('AutoCAD.Application')
print('Attached AutoCAD', app.Version)
doc = app.Documents.Open(path, True)
try:
    print('DOC', doc.FullName)
    print('ActiveDimStyle', doc.ActiveDimStyle.Name)
    print('ActiveTextStyle', doc.ActiveTextStyle.Name)
    for var in ['DIMSTYLE', 'TEXTSTYLE', 'DIMTXT', 'DIMSCALE', 'DIMCLRT', 'DIMTXSTY', 'DIMASZ', 'DIMDEC', 'TEXTSIZE', 'TEXTSTYLE']:
        try:
            print('VAR', var, '=', doc.GetVariable(var))
        except Exception as e:
            print('VAR', var, 'ERR', e)

    def dump_style(ts):
        out = {}
        for attr in ['Name', 'FontFile', 'BigFontFile', 'Height', 'Width', 'ObliqueAngle']:
            try:
                out[attr] = getattr(ts, attr)
            except Exception as e:
                out[attr] = 'ERR:' + str(e)[:40]
        print('TEXTSTYLE', out)

    for name in ['STANDARD', 'SLDTEXTSTYLE0', 'SLDTEXTSTYLE4']:
        try:
            dump_style(doc.TextStyles.Item(name))
        except Exception as e:
            print('TEXTSTYLE', name, 'ERR', e)

    # iterate all text styles
    print('TEXTSTYLES count', doc.TextStyles.Count)
    for i in range(doc.TextStyles.Count):
        try:
            dump_style(doc.TextStyles.Item(i))
        except Exception as e:
            print('TS err', e)

    # dimstyles: check text style of active + ISO-25 + Standard via DIMTXSTY after switching? just list count/names
    print('DIMSTYLES count', doc.DimStyles.Count)
    for name in ['SLDDIMSTYLE3', 'ISO-25', 'Standard']:
        try:
            d = doc.DimStyles.Item(name)
            print('DIMSTYLE', name, 'OK', 'Active=', path and (doc.ActiveDimStyle.Name == name))
        except Exception as e:
            print('DIMSTYLE', name, 'ERR', e)
finally:
    try:
        doc.Close(False)
    except Exception as e:
        print('close err', e)
