// Copyright (c) AndrewMD5; Modified in 2026 by EmikoTabaka — Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System.Drawing;

namespace BorderlessGaming.Logic.Models
{
    public class PRectangle
    {
        public int X { get; set; }

        public int Y { get; set; }

        public int Width { get; set; }

        public int Height { get; set; }


        public static PRectangle ToPRectangle(Rectangle rectangle)
        {
            return new PRectangle
            {
                Height = rectangle.Height,
                Width = rectangle.Width,
                X = rectangle.X,
                Y = rectangle.Y
            };
        }


        public override bool Equals(object obj)
        {
            return obj is PRectangle rect && X == rect.X && Y == rect.Y && Height == rect.Height && Width == rect.Width;
        }

     

        public override int GetHashCode()
        {
            unchecked
            {
                var hashCode = X;
                hashCode = (hashCode * 397) ^ Y;
                hashCode = (hashCode * 397) ^ Width;
                hashCode = (hashCode * 397) ^ Height;
                return hashCode;
            }
        }

        public static Rectangle ToRectangle(PRectangle pRectangle)
        {
            if (pRectangle == null)
            {
                return Rectangle.Empty;
            }

            return new Rectangle
            {
                Height = pRectangle.Height,
                Width = pRectangle.Width,
                X = pRectangle.X,
                Y = pRectangle.Y
            };
        }
    }
}