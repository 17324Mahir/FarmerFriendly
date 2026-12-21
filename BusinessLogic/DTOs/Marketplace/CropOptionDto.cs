namespace HarvestBridge.BLL.DTOs.Marketplace;

public sealed record CropOptionDto(
    long CropId,
    string CropName,
    IReadOnlyList<GradeOptionDto> Grades);

public sealed record GradeOptionDto(long GradeId, string GradeCode);
