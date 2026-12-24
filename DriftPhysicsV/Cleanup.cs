using System;
using System.Collections.Generic;

namespace DriftPhysics
{
    /// <summary>Steps of a cleanup, each run even when one before it throws. Uses no game calls.</summary>
    static class Cleanup
    {
        /// <summary>Runs the steps in order, then throws an AggregateException with what they threw, if anything.</summary>
        public static void Run(params Action[] steps)
        {
            var errors = new List<Exception>();
            foreach (Action step in steps)
            {
                try
                {
                    step();
                }
                catch (Exception e)
                {
                    errors.Add(e);
                }
            }
            if (errors.Count > 0)
            {
                throw new AggregateException(errors);
            }
        }
    }
}
