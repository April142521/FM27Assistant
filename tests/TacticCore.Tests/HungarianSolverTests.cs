using System;
using System.Collections.Generic;
using System.Diagnostics;
using FM27Assistant.TacticCore;
using Xunit;

namespace FM27Assistant.TacticCore.Tests
{
    public class HungarianSolverTests
    {
        private static double BruteForceMaxWeight(double[,] w)
        {
            int rows = w.GetLength(0);
            int cols = w.GetLength(1);
            bool[] used = new bool[cols];
            double best = double.NegativeInfinity;

            void Dfs(int r, double acc)
            {
                if (r == rows)
                {
                    if (acc > best) best = acc;
                    return;
                }
                for (int c = 0; c < cols; c++)
                {
                    if (used[c]) continue;
                    used[c] = true;
                    Dfs(r + 1, acc + w[r, c]);
                    used[c] = false;
                }
            }

            Dfs(0, 0.0);
            return best;
        }

        [Fact]
        public void SolveMaxWeight_MatchesBruteForce_On50RandomRectangularMatrices()
        {
            var rng = new Random(42);
            for (int t = 0; t < 50; t++)
            {
                int rows = (t % 2 == 0) ? 5 : 6;
                int cols = (t % 2 == 0) ? 8 : 7;
                var w = new double[rows, cols];
                for (int r = 0; r < rows; r++)
                {
                    for (int c = 0; c < cols; c++)
                    {
                        w[r, c] = Math.Round((rng.NextDouble() * 140.0) - 20.0, 2);
                    }
                }

                double expected = BruteForceMaxWeight(w);
                var result = HungarianSolver.SolveMaxWeight(w);

                Assert.Equal(rows, result.ColForRow.Length);
                var seen = new HashSet<int>();
                double actualSum = 0;
                for (int r = 0; r < rows; r++)
                {
                    int c = result.ColForRow[r];
                    Assert.InRange(c, 0, cols - 1);
                    Assert.True(seen.Add(c), "Assigned columns must be unique");
                    actualSum += w[r, c];
                }

                Assert.Equal(expected, result.TotalWeight, 6);
                Assert.Equal(expected, actualSum, 6);
            }
        }

        [Fact]
        public void SolveMaxWeight_HandlesAllZeroAndEqualMatrix()
        {
            var zeros = new double[10, 15];
            var resZero = HungarianSolver.SolveMaxWeight(zeros);
            Assert.Equal(10, resZero.ColForRow.Length);
            Assert.Equal(10, new HashSet<int>(resZero.ColForRow).Count);
            Assert.Equal(0.0, resZero.TotalWeight, 6);

            var eq = new double[10, 15];
            for (int r = 0; r < 10; r++)
                for (int c = 0; c < 15; c++)
                    eq[r, c] = 42.5;

            var resEq = HungarianSolver.SolveMaxWeight(eq);
            Assert.Equal(10, new HashSet<int>(resEq.ColForRow).Count);
            Assert.Equal(425.0, resEq.TotalWeight, 6);
        }

        [Fact]
        public void SolveMaxWeight_AvoidsLargeNegativeForbiddenWeights()
        {
            var w = new double[3, 4]
            {
                { -1e6, 50, -1e6, 10 },
                { 80, -1e6, -1e6, 70 },
                { -1e6, -1e6, 60, -1e6 }
            };
            var res = HungarianSolver.SolveMaxWeight(w);
            Assert.Equal(1, res.ColForRow[0]);
            Assert.Equal(0, res.ColForRow[1]);
            Assert.Equal(2, res.ColForRow[2]);
            Assert.Equal(190.0, res.TotalWeight, 6);
        }

        [Fact]
        public void SolveMaxWeight_HandlesMoreRowsThanCols()
        {
            var w = new double[5, 3]
            {
                { 10, 20, 30 },
                { 90, 5, 5 },
                { 1, 1, 1 },
                { 5, 85, 5 },
                { 5, 5, 80 }
            };
            var res = HungarianSolver.SolveMaxWeight(w);
            Assert.Equal(5, res.ColForRow.Length);
            int assigned = 0;
            var used = new HashSet<int>();
            for (int r = 0; r < 5; r++)
            {
                if (res.ColForRow[r] >= 0)
                {
                    assigned++;
                    Assert.True(used.Add(res.ColForRow[r]));
                }
            }
            Assert.Equal(3, assigned);
            Assert.Equal(255.0, res.TotalWeight, 6);
        }

        [Fact]
        public void SolveMaxWeight_10x20PerformanceUnder150MsFor1000Runs()
        {
            var rng = new Random(123);
            var w = new double[10, 20];
            for (int r = 0; r < 10; r++)
                for (int c = 0; c < 20; c++)
                    w[r, c] = rng.NextDouble() * 100.0;

            // Warmup JIT
            HungarianSolver.SolveMaxWeight(w);

            var sw = Stopwatch.StartNew();
            double checksum = 0;
            for (int i = 0; i < 1000; i++)
            {
                w[i % 10, i % 20] = (i % 100);
                checksum += HungarianSolver.SolveMaxWeight(w).TotalWeight;
            }
            sw.Stop();
            Assert.True(checksum > 0);
            Assert.True(sw.ElapsedMilliseconds < 150, $"Expected <150ms for 1000 solves, took {sw.ElapsedMilliseconds}ms");
        }
    }
}
