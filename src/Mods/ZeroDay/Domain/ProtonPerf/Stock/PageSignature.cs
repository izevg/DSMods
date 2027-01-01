using System.Text;

namespace DojinshiShop.ZeroDay.Domain.ProtonPerf;

public static class PageSignature
{
    public static bool ContentEquals(StringBuilder signature, string? previous)
    {
        if (previous is null || previous.Length != signature.Length)
        {
            return false;
        }

        for (int index = signature.Length - 1; index >= 0; index--)
        {
            if (signature[index] != previous[index])
            {
                return false;
            }
        }

        return true;
    }
}
