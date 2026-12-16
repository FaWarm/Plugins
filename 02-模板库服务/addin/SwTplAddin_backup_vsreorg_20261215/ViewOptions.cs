using System;

namespace SwTplAddin
{
    /// <summary>下拉选项：分类（按 id）。ToSting 显示名称。</summary>
    internal sealed class CategoryOpt
    {
        public long Id { get; private set; }
        public string Name { get; private set; }
        public CategoryOpt(long id, string name) { Id = id; Name = name; }
        public override string ToString() { return Name; }
    }

    /// <summary>下拉选项：模板状态（按编码）。</summary>
    internal sealed class StatusOpt
    {
        public string Code { get; private set; }
        public string Name { get; private set; }
        public StatusOpt(string code, string name) { Code = code; Name = name; }
        public override string ToString() { return Name; }
    }
}
