using System.Text.Json.Serialization;

namespace KuroakiGimmick.Core;

/// <summary>为工程、设置、对象定义和诊断等 JSON 根类型生成序列化元数据。</summary>
[JsonSerializable(typeof(Editing.EditorRecovery))]
[JsonSerializable(typeof(ViewerProject))]
[JsonSerializable(typeof(ViewerSettings))]
[JsonSerializable(typeof(DockLayoutFile))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(Dictionary<string, string[]>))]
[JsonSerializable(typeof(Dictionary<string, int>))]
[JsonSerializable(typeof(Dictionary<int, string>))]
[JsonSerializable(typeof(Dictionary<string, Dictionary<string, GimmickScalar>>))]
[JsonSerializable(typeof(Dictionary<string, GimmickSprite>))]
[JsonSerializable(typeof(GimmickDefinition))]
[JsonSerializable(typeof(GameFxProfile.Layer))]
[JsonSerializable(typeof(GameUiAssets.Pack))]
[JsonSerializable(typeof(RoomAssociations.Catalog))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(float[]))]
[JsonSerializable(typeof(double))]
[JsonSerializable(typeof(CustomTimeline.Ignored[]))]
[JsonSerializable(typeof(ChartPlaybackMap.Segment[]))]
[JsonSerializable(typeof(ChartPlaybackMap.Control[]))]
[JsonSerializable(typeof(Diagnostic[]))]
[JsonSerializable(typeof(SongMetadata))]
internal partial class AppJsonContext : JsonSerializerContext;
