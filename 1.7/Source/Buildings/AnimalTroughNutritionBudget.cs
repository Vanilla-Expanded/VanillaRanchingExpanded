using System;
using System.Collections.Generic;

namespace VanillaRanchingExpanded
{
    // Allocate each food supply once, allowing earlier allocations to move when a more restricted food arrives.
    internal sealed class AnimalTroughNutritionBudget
    {
        private const double Tolerance = 0.000001d;
        private const int Source = 0;
        private const int Sink = 1;
        private readonly List<List<Edge>> edges = new List<List<Edge>>();
        private readonly int animalCount;
        private double unmetNutrition;

        internal AnimalTroughNutritionBudget(float[] demand)
        {
            animalCount = demand.Length;
            AddNode();
            AddNode();
            for (int i = 0; i < demand.Length; i++)
            {
                AddNode();
                double amount = Math.Max(0d, demand[i]);
                AddEdge(i + 2, Sink, amount);
                unmetNutrition += amount;
            }
        }

        internal bool NeedsFood => unmetNutrition > Tolerance;

        internal void AddFood(float nutrition, bool[] edible)
        {
            if (!NeedsFood || nutrition <= Tolerance) return;
            int food = AddNode();
            AddEdge(Source, food, nutrition);
            for (int i = 0; i < animalCount; i++)
            {
                if (edible[i]) AddEdge(food, i + 2, nutrition);
            }
            AllocateFood();
        }

        private int AddNode()
        {
            edges.Add(new List<Edge>());
            return edges.Count - 1;
        }

        private void AddEdge(int from, int to, double capacity)
        {
            var forward = new Edge(to, edges[to].Count, capacity);
            var reverse = new Edge(from, edges[from].Count, 0f);
            edges[from].Add(forward);
            edges[to].Add(reverse);
        }

        private void AllocateFood()
        {
            var previousNode = new int[edges.Count];
            var previousEdge = new int[edges.Count];
            var queue = new Queue<int>();
            while (NeedsFood)
            {
                Array.Fill(previousNode, -1);
                previousNode[Source] = Source;
                queue.Clear();
                queue.Enqueue(Source);
                while (queue.Count > 0 && previousNode[Sink] < 0)
                {
                    int from = queue.Dequeue();
                    for (int i = 0; i < edges[from].Count; i++)
                    {
                        Edge edge = edges[from][i];
                        if (edge.capacity <= Tolerance || previousNode[edge.to] >= 0) continue;
                        previousNode[edge.to] = from;
                        previousEdge[edge.to] = i;
                        queue.Enqueue(edge.to);
                    }
                }
                if (previousNode[Sink] < 0) return;

                double amount = unmetNutrition;
                for (int to = Sink; to != Source; to = previousNode[to])
                    amount = Math.Min(amount, edges[previousNode[to]][previousEdge[to]].capacity);
                for (int to = Sink; to != Source; to = previousNode[to])
                {
                    Edge edge = edges[previousNode[to]][previousEdge[to]];
                    edge.capacity -= amount;
                    edges[to][edge.reverse].capacity += amount;
                }
                unmetNutrition = Math.Max(0d, unmetNutrition - amount);
            }
        }

        private sealed class Edge
        {
            internal readonly int to;
            internal readonly int reverse;
            internal double capacity;

            internal Edge(int to, int reverse, double capacity)
            {
                this.to = to;
                this.reverse = reverse;
                this.capacity = capacity;
            }
        }
    }
}
