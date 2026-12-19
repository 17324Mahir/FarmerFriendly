namespace HarvestBridge.BLL.DTOs.Marketplace
{
    public class PageDto<T>
    {
        public List<T> Items { get; set; } = new List<T>();

        public string? NextCursor { get; set; }
    }
}