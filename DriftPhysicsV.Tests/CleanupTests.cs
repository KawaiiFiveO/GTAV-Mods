using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace DriftPhysics.Tests
{
    public class CleanupTests
    {
        [Fact]
        public void RunsEveryStepInOrderAndThrowsAfterTheLast()
        {
            var ran = new List<int>();
            AggregateException e = Assert.Throws<AggregateException>(() => Cleanup.Run(
                () => ran.Add(1),
                () => throw new IOException("log"),
                () => ran.Add(2),
                () => throw new InvalidOperationException("stamp"),
                () => ran.Add(3)));

            Assert.Equal(new[] { 1, 2, 3 }, ran);
            Assert.Equal(new[] { typeof(IOException), typeof(InvalidOperationException) }, new[] { e.InnerExceptions[0].GetType(), e.InnerExceptions[1].GetType() });
        }

        [Fact]
        public void ThrowsNothingWhenNoStepDoes()
        {
            int ran = 0;
            Cleanup.Run(() => ran++, () => ran++);
            Assert.Equal(2, ran);
        }
    }
}
