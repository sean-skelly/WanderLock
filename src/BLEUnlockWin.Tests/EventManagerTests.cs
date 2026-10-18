using BLEUnlockWin.Model.Services;
using Xunit;

namespace BLEUnlockWin.Tests;

public class EventManagerTests
{
    [Fact]
    public void Constructor_CreatesEventManager()
    {
        using var manager = new EventManager();
        Assert.NotNull(manager);
    }

    [Fact]
    public void Subscribe_UnsubscribePreventsInvocation()
    {
        using var manager = new EventManager();
        bool calledAfterUnsubscribe = false;
        
        manager.Subscribe<int>(val => calledAfterUnsubscribe = true);
        manager.Unsubscribe<int>();
        
        manager.Publish(42); 
        
        Assert.False(calledAfterUnsubscribe, "Handler should not be called after Unsubscribe");
    }

    [Fact]
    public void Publish_SimpleValue()
    {
        using var manager = new EventManager();
        int received = 0;
        
        manager.Subscribe<int>(val => received = val);
        manager.Publish(123);
        
        Assert.Equal(123, received);
    }

    [Fact]
    public void Publish_IgnoreNonMatchingType()
    {
        using var manager = new EventManager();
        bool handlerCalled = false;
        
        manager.Subscribe<string>(s => handlerCalled = true);
        manager.Publish(42); 
        
        Assert.False(handlerCalled, "String handler should not be invoked for int");
    }

    [Fact]
    public void Publish_MultipleHandlersAllInvoked()
    {
        using var manager = new EventManager();
        List<int> values = new();
        
        manager.Subscribe<int>(v => values.Add(v));
        manager.Subscribe<int>(v => values.Add(v * 2));
        manager.Subscribe<int>(v => values.Add(v / 2));
        
        manager.Publish(10);
        
        Assert.Equal(3, values.Count);
    }

    [Fact]
    public void Publish_HandlesExceptionGracefully()
    {
        using var manager = new EventManager();
        
        // Subscribe handler that throws - should NOT crash the publish (graceful handling)
        manager.Subscribe<int>(_ => throw new InvalidOperationException("Test"));
        
        // The exception is caught internally, so no exception propagates
        try
        {
            manager.Publish(42);
        }
        catch
        {
            Assert.Fail("Publish should handle handler exceptions gracefully");
        }
    }

    [Fact]
    public void Publish_NullData()
    {
        using var manager = new EventManager();
        
        // Should not throw when publishing null - just silently ignored if no handlers
        try
        {
            manager.Publish(null);
        }
        catch
        {
            Assert.Fail("Publishing null should not throw");
        }
    }

    [Fact]
    public void Dispose_ThrowsOnFurtherPublish()
    {
        using var manager = new EventManager();
        
        manager.Subscribe<int>(v => {});
        manager.Publish(42);
        manager.Dispose();
        
        // Should throw when publishing after dispose
        Assert.ThrowsAny<Exception>(() => manager.Publish(42));
    }

    [Fact]
    public void Publish_GenericObject()
    {
        using var manager = new EventManager();
        
        // Subscribe to generic object and publish specific type
        Action<object> handler = (d) => Assert.True(d is string);
        manager.Subscribe<object>(handler);
        
        manager.Publish("test");
    }

    [Fact]
    public void Publish_TupleType()
    {
        using var manager = new EventManager();
        bool handlerCalled = false;
        
        // Subscribe to tuple
        Action<(string, string)> handler = _ => handlerCalled = true;
        manager.Subscribe<(string, string)>(handler);
        
        var testData = ("a", "b");
        manager.Publish(testData);
        
        Assert.True(handlerCalled);
    }

    [Fact]
    public void Subscribe_OrderPreserved()
    {
        using var manager = new EventManager();
        List<int> order = new();
        
        Action<int> h1 = _ => order.Add(1);
        Action<int> h2 = _ => order.Add(2);
        Action<int> h3 = _ => order.Add(3);
        
        manager.Subscribe<int>(h1);
        manager.Subscribe<int>(h2);
        manager.Subscribe<int>(h3);
        
        manager.Publish(42);
        
        Assert.Equal(new[] { 1, 2, 3 }, order.ToArray());
    }

    [Fact]
    public void Subscribe_DuplicateHandlerInvokedTwice()
    {
        using var manager = new EventManager();
        int count = 0;
        
        Action<int> handler = _ => count++;
        manager.Subscribe<int>(handler);
        manager.Subscribe<int>(handler); 
        
        manager.Publish(42);
        
        Assert.Equal(2, count);
    }
}
