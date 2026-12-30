using Contoso.Goods;
using Newtonsoft.Json;

namespace Contoso.Shop;

public static class Orders
{
    public static void Send()
    {
        Box.Put("one");
        JsonConvert.SerializeObject(1);
    }
}
