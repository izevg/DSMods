namespace DojinshiShop.ZeroDay.Domain.VisibilityUi;

public static class WipeClose
{
    public static bool ShouldClose<TDialogue, TGallery>(bool isOpen, object? screen)
    {
        return isOpen && (screen is TDialogue || screen is TGallery);
    }
}
