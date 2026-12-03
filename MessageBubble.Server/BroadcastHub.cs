using System.Threading.Channels;

namespace MessageBubble.Server;

internal sealed class BroadcastHub
{
    private readonly object _gate = new();
    private readonly HashSet<Subscriber> _subscribers = [];

    internal int Count
    {
        get { lock (_gate) { return _subscribers.Count; } }
    }

    internal Subscriber Subscribe()
    {
        lock (_gate)
        {
            var subscriber = new Subscriber(this);
            _subscribers.Add(subscriber);
            return subscriber;
        }
    }

    internal void Publish(string frame)
    {
        lock (_gate)
        {
            // 同一顺序写入所有订阅者的独立队列；不在发布请求中等待网络写入。
            _subscribers.RemoveWhere(subscriber =>
            {
                if (subscriber.Queue.Writer.TryWrite(frame))
                {
                    return false;
                }

                subscriber.Disconnect();
                return true;
            });
        }
    }

    internal sealed class Subscriber(BroadcastHub hub) : IDisposable
    {
        internal Channel<string> Queue { get; } = Channel.CreateBounded<string>(new BoundedChannelOptions(64)
        {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.Wait
        });

        internal volatile bool IsDisconnected;

        internal void Disconnect()
        {
            IsDisconnected = true;
            Queue.Writer.TryComplete();
        }

        public void Dispose()
        {
            lock (hub._gate)
            {
                hub._subscribers.Remove(this);
                Queue.Writer.TryComplete();
            }
        }
    }
}
