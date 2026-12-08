using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Small Mamdani fuzzy engine, written by hand (no library) so every step is easy to explain:
///  1. Fuzzification   - crisp input -> membership degree (0..1) in each fuzzy set.
///  2. Rule evaluation - IF a is A AND b is B THEN out is C. AND = min.
///  3. Implication     - each rule clips (min) its output set at the rule strength.
///  4. Aggregation     - all clipped output sets are combined with max.
///  5. Defuzzification - centroid (center of gravity) of the aggregated shape.
/// </summary>
namespace Fuzzy
{
    /// <summary>
    /// Trapezoid membership function (a, b, c, d):
    /// 0 before a, rises to 1 at b, stays 1 until c, falls to 0 at d.
    /// A triangle is a trapezoid with b == c. Shoulders use a == b or c == d.
    /// </summary>
    [System.Serializable]
    public class FuzzySet
    {
        public string name;
        public float a, b, c, d;

        public FuzzySet(string name, float a, float b, float c, float d)
        {
            this.name = name; this.a = a; this.b = b; this.c = c; this.d = d;
        }

        public static FuzzySet Triangle(string name, float a, float peak, float d) => new FuzzySet(name, a, peak, peak, d);
        public static FuzzySet Trapezoid(string name, float a, float b, float c, float d) => new FuzzySet(name, a, b, c, d);

        public float Membership(float x)
        {
            if (x < a || x > d) return 0f;
            if (x >= b && x <= c) return 1f;
            if (x < b) return b - a <= 0f ? 1f : (x - a) / (b - a);   // rising edge
            return d - c <= 0f ? 1f : (d - x) / (d - c);               // falling edge
        }
    }

    /// <summary>A linguistic variable (e.g. "Rasio Belakang") with its fuzzy sets.</summary>
    public class FuzzyVariable
    {
        public readonly string name;
        public readonly float min, max;
        public readonly List<FuzzySet> sets = new List<FuzzySet>();

        public FuzzyVariable(string name, float min, float max) { this.name = name; this.min = min; this.max = max; }

        public FuzzyVariable Add(FuzzySet s) { sets.Add(s); return this; }

        public FuzzySet Get(string setName)
        {
            foreach (FuzzySet s in sets) if (s.name == setName) return s;
            throw new System.ArgumentException($"Fuzzy set '{setName}' not found in '{name}'.");
        }

        /// <summary>Fuzzification: membership degree of x in every set.</summary>
        public float[] Fuzzify(float x)
        {
            x = Mathf.Clamp(x, min, max);
            float[] m = new float[sets.Count];
            for (int i = 0; i < sets.Count; i++) m[i] = sets[i].Membership(x);
            return m;
        }
    }

    /// <summary>IF input1 is set1 AND input2 is set2 THEN output is outSet.</summary>
    public class FuzzyRule
    {
        public readonly FuzzySet[] antecedents; // one per input (same order as the inputs)
        public readonly FuzzySet consequent;
        public float strength;                   // filled in on every Evaluate (for the debug UI)

        public FuzzyRule(FuzzySet consequent, params FuzzySet[] antecedents)
        {
            this.consequent = consequent;
            this.antecedents = antecedents;
        }

        public override string ToString()
        {
            var sb = new System.Text.StringBuilder("IF ");
            for (int i = 0; i < antecedents.Length; i++)
            {
                if (i > 0) sb.Append(" AND ");
                sb.Append(antecedents[i].name);
            }
            sb.Append(" THEN ").Append(consequent.name);
            return sb.ToString();
        }
    }

    /// <summary>Mamdani inference system: N inputs, 1 output, min-AND, min-implication, max-aggregation, centroid.</summary>
    public class MamdaniSystem
    {
        public readonly FuzzyVariable[] inputs;
        public readonly FuzzyVariable output;
        public readonly List<FuzzyRule> rules = new List<FuzzyRule>();
        /// <summary>Number of points used to compute the centroid.</summary>
        public int resolution = 201;

        /// <summary>Aggregated output shape of the last Evaluate (for the debug UI).</summary>
        public float[] lastAggregate;

        public MamdaniSystem(FuzzyVariable output, params FuzzyVariable[] inputs)
        {
            this.output = output;
            this.inputs = inputs;
        }

        public void AddRule(FuzzyRule rule)
        {
            if (rule.antecedents.Length != inputs.Length)
                throw new System.ArgumentException("A rule needs one set per input.");
            rules.Add(rule);
        }

        public float Evaluate(params float[] crisp)
        {
            // 1 + 2. Fuzzification and rule strength (AND = min).
            foreach (FuzzyRule r in rules)
            {
                float s = 1f;
                for (int i = 0; i < inputs.Length; i++)
                {
                    float x = Mathf.Clamp(crisp[i], inputs[i].min, inputs[i].max);
                    s = Mathf.Min(s, r.antecedents[i].Membership(x));
                }
                r.strength = s;
            }

            // 3 + 4. Implication (clip with min) and aggregation (max), sampled over the output range.
            if (lastAggregate == null || lastAggregate.Length != resolution) lastAggregate = new float[resolution];
            float step = (output.max - output.min) / (resolution - 1);
            float num = 0f, den = 0f;
            for (int k = 0; k < resolution; k++)
            {
                float y = output.min + k * step;
                float mu = 0f;
                foreach (FuzzyRule r in rules)
                {
                    if (r.strength <= 0f) continue;
                    mu = Mathf.Max(mu, Mathf.Min(r.strength, r.consequent.Membership(y)));
                }
                lastAggregate[k] = mu;

                // 5. Centroid: sum(y * mu) / sum(mu).
                num += y * mu;
                den += mu;
            }

            // No rule fired at all: return the bottom of the range.
            return den > 0f ? num / den : output.min;
        }
    }
}
