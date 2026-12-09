// 提供编辑器 proxy 参考线使用的顶点投影 shader 源；游戏帧 proxy 均由 KenomaGMK.SDL3.ProxyShaders 执行。

namespace KuroakiGimmick.Graphics;

public sealed partial class SceneRenderer
{
    internal static readonly string ProxyGuideVertexSource = """
        #version 330 core
        layout(location=0) in vec2 a_position;
        layout(location=1) in vec2 a_uv;
        layout(location=2) in vec4 a_color;
        uniform vec2 u_resolution;
        uniform vec4 proxyRowX;
        uniform vec4 proxyRowY;
        uniform vec4 proxyRowW;
        uniform vec4 guideViewport;
        out vec2 v_vTexcoord;
        out vec4 v_vColour;
        void main() {
            vec4 source = vec4(a_position, 0.0, 1.0);
            vec2 p = vec2(dot(source, proxyRowX), dot(source, proxyRowY));
            float w = dot(source, proxyRowW);
            p = p * guideViewport.zw + guideViewport.xy * w;
            gl_Position = vec4(2.0 * p.x / u_resolution.x - w,
                               w - 2.0 * p.y / u_resolution.y, 0.0, w);
            v_vTexcoord = a_uv;
            v_vColour = a_color;
        }
        """;
}
