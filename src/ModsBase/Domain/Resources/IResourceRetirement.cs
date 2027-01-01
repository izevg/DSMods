namespace DojinshiShop.ModsBase.Domain.Resources;

public interface IResourceRetirement<in T>
{
    void Retire(T resource);
}
