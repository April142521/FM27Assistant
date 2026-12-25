using System;

namespace FM27Assistant.TacticCore
{
    public readonly struct AssignmentResult
    {
        public readonly int[] ColForRow;
        public readonly double TotalWeight;

        public AssignmentResult(int[] colForRow, double totalWeight)
        {
            ColForRow = colForRow;
            TotalWeight = totalWeight;
        }
    }

    /// <summary>
    /// Exact O(R^2 * C) maximum-weight rectangular assignment solver (Kuhn-Munkres / Hungarian).
    /// Supports both R <= C and R > C (unassigned rows get -1).
    /// </summary>
    public static class HungarianSolver
    {
        public static AssignmentResult SolveMaxWeight(double[,] weights)
        {
            if (weights == null)
                return new AssignmentResult(Array.Empty<int>(), 0.0);

            int rows = weights.GetLength(0);
            int cols = weights.GetLength(1);
            if (rows == 0 || cols == 0)
            {
                var empty = new int[rows];
                for (int r = 0; r < rows; r++) empty[r] = -1;
                return new AssignmentResult(empty, 0.0);
            }

            if (rows > cols)
            {
                // Transpose so rows <= cols, solve, then map back.
                var transposed = new double[cols, rows];
                for (int r = 0; r < rows; r++)
                    for (int c = 0; c < cols; c++)
                        transposed[c, r] = weights[r, c];

                var sub = SolveRowsLeqCols(transposed, cols, rows);
                var mapped = new int[rows];
                for (int r = 0; r < rows; r++) mapped[r] = -1;
                double total = 0.0;
                for (int c = 0; c < cols; c++)
                {
                    int r = sub.ColForRow[c];
                    if (r >= 0 && r < rows)
                    {
                        mapped[r] = c;
                        total += Sanitize(weights[r, c]);
                    }
                }
                return new AssignmentResult(mapped, total);
            }

            return SolveRowsLeqCols(weights, rows, cols);
        }

        private static AssignmentResult SolveRowsLeqCols(double[,] weights, int n, int m)
        {
            double maxVal = double.NegativeInfinity;
            for (int r = 0; r < n; r++)
            {
                for (int c = 0; c < m; c++)
                {
                    double v = Sanitize(weights[r, c]);
                    if (v > maxVal) maxVal = v;
                }
            }
            if (double.IsNegativeInfinity(maxVal)) maxVal = 0.0;

            var u = new double[n + 1];
            var vPot = new double[m + 1];
            var p = new int[m + 1];
            var way = new int[m + 1];
            var minv = new double[m + 1];
            var used = new bool[m + 1];

            for (int i = 1; i <= n; i++)
            {
                p[0] = i;
                int j0 = 0;
                for (int j = 0; j <= m; j++)
                {
                    minv[j] = double.PositiveInfinity;
                    used[j] = false;
                }

                do
                {
                    used[j0] = true;
                    int i0 = p[j0];
                    double delta = double.PositiveInfinity;
                    int j1 = 0;

                    for (int j = 1; j <= m; j++)
                    {
                        if (used[j]) continue;
                        double cost = maxVal - Sanitize(weights[i0 - 1, j - 1]);
                        double cur = cost - u[i0] - vPot[j];
                        if (cur < minv[j])
                        {
                            minv[j] = cur;
                            way[j] = j0;
                        }
                        if (minv[j] < delta)
                        {
                            delta = minv[j];
                            j1 = j;
                        }
                    }

                    for (int j = 0; j <= m; j++)
                    {
                        if (used[j])
                        {
                            u[p[j]] += delta;
                            vPot[j] -= delta;
                        }
                        else
                        {
                            minv[j] -= delta;
                        }
                    }

                    j0 = j1;
                }
                while (p[j0] != 0);

                do
                {
                    int j1 = way[j0];
                    p[j0] = p[j1];
                    j0 = j1;
                }
                while (j0 != 0);
            }

            var ans = new int[n];
            for (int i = 0; i < n; i++) ans[i] = -1;
            for (int j = 1; j <= m; j++)
            {
                if (p[j] > 0)
                    ans[p[j] - 1] = j - 1;
            }

            double total = 0.0;
            for (int i = 0; i < n; i++)
            {
                if (ans[i] >= 0)
                    total += Sanitize(weights[i, ans[i]]);
            }

            return new AssignmentResult(ans, total);
        }

        private static double Sanitize(double v)
        {
            if (double.IsNaN(v)) return -1e9;
            if (double.IsNegativeInfinity(v)) return -1e9;
            if (double.IsPositiveInfinity(v)) return 1e9;
            return v;
        }
    }
}
