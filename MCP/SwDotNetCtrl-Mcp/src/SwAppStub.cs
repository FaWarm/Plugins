using SolidWorks.Interop.sldworks;

namespace SwTplAddin
{
    /// <summary>
    /// MCP 进程内的轻量替代：TplDirectService 原先查 Add-in 单例，再回落 ROT。
    /// 这里没有 Add-in 单例，因此始终回落到 Marshal.GetActiveObject。
    /// </summary>
    public class SwTplConnect
    {
        public static SwTplConnect Instance { get; set; }
        public ISldWorks SwApp { get; set; }
    }
}
