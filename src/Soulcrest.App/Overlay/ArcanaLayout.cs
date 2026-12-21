using OpenCvSharp;
using Soulcrest.Core.Combat;

namespace Soulcrest.App.Overlay;

internal readonly record struct ArcanaLayout(float Pitch, int Columns, int StatRows)
{
    internal float Column(int width, int index) => width / 2f + (index - (Columns - 1) / 2f) * 7.8f * Pitch;
    internal float Row(int index) => (14.5f + StatRows + index) * Pitch;

    // The title and results scale from the top, the confirmation bar from the bottom.
    // Infer the actual pitch from the cyan book icons instead of assuming desktop DPI.
    internal static ArcanaLayout? Find(Mat frame, ArcanaCard card, int[][] skills)
    {
        if (frame.Empty() || frame.Type() != MatType.CV_8UC3 || skills.Length == 0) return null;
        int w = frame.Width, h = frame.Height;
        int best = 0;
        ArcanaLayout? match = null;
        for (float p = Math.Max(10, h / 50); p <= h / 27f; p += .25f)
        {
            var layout = new ArcanaLayout(p, skills.Length, card == ArcanaCard.Scale ? 2 : 1);
            if (layout.Column(w, 0) < 3.8f * p || layout.Row(4) > h - 6 * p) continue;
            if (!Gold(-3) || !Gold(3)) continue;
            int score = 0;
            bool valid = true;
            for (int i = 0; i < skills.Length && valid; i++)
            {
                float x = layout.Column(w, i);
                for (int j = 0; j < skills[i].Length; j++)
                {
                    float y = layout.Row(j);
                    int ink = Cyan(x, y);
                    if (ink < 15 || !HasLevel(x, y)) { valid = false; break; }
                    score += ink;
                }
                if (Cyan(x, layout.Row(skills[i].Length)) >= 15) valid = false;
            }
            if (!valid || score <= best) continue;
            if (layout.Column(w, -1) > 3 * p && (Cyan(layout.Column(w, -1), layout.Row(0)) >= 15 ||
                Cyan(layout.Column(w, skills.Length), layout.Row(0)) >= 15)) continue;
            best = score;
            match = layout;

            bool Gold(int side)
            {
                var pixel = frame.At<Vec3b>((int)(h - 4.75f * p), (int)(w / 2f + side * p));
                return pixel.Item2 > 180 && pixel.Item1 > 110 && pixel.Item0 < 135;
            }

            int Cyan(float x, float y)
            {
                int count = 0;
                for (int dy = -4; dy <= 4; dy++)
                for (int dx = -3; dx <= 3; dx++)
                {
                    var pixel = frame.At<Vec3b>((int)(y + dy * .05f * p), (int)(x + (dx * .05f - 2.625f) * p));
                    if (pixel.Item0 > 150 && pixel.Item1 > 145 && pixel.Item2 < 90) count++;
                }
                return count;
            }

            bool HasLevel(float x, float y)
            {
                for (int dy = -2; dy <= 2; dy++)
                for (int dx = 30; dx <= 54; dx++)
                {
                    var pixel = frame.At<Vec3b>((int)(y + dy * .06f * p), (int)(x + dx * .05f * p));
                    if (pixel.Item0 > 180 && pixel.Item1 > 180 && pixel.Item2 > 180) return true;
                }
                return false;
            }
        }
        return match;
    }
}
