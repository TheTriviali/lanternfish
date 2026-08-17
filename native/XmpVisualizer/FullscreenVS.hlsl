// The one vertex shader every scene shares. Scenes never author their own (see
// XboxMusicPlayer/Visualizer/Scenes/CLAUDE.md: "You never write a vertex shader").
//
// Draws a single oversized triangle from SV_VertexID alone - no vertex buffer, no input
// layout. Covering the screen with one triangle rather than two rasterizes each pixel in a
// single pass with no seam along the diagonal, which matters here because feedback scenes
// sample PreviousFrame and a quad's shared edge shows up as a visible line over time.
//
// uv is [0,1] with origin TOP-LEFT, matching the scene contract. The y flip lives in the
// position math (float2(2,-2) + float2(-1,1)), so scenes get top-left uv while the clip
// space stays right way up.
struct VSOut
{
    float4 pos : SV_Position;
    float2 uv  : TEXCOORD0;
};

VSOut main(uint id : SV_VertexID)
{
    VSOut o;
    o.uv  = float2((id << 1) & 2, id & 2);
    o.pos = float4(o.uv * float2(2, -2) + float2(-1, 1), 0, 1);
    return o;
}
