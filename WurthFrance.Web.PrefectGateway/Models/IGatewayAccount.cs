namespace WurthFrance.Web.PrefectGateway.Models
{
    public interface IGatewayAccount
    {
        public Guid Id { get; }
        public string Name { get; }
    }

    public class GatewayAccount : IGatewayAccount
    {
        public Guid Id { get; init; } = new Guid();
        public required string Name { get; init; }
    }
}
