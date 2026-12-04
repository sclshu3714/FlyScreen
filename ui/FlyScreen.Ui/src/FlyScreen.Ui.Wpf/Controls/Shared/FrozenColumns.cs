namespace FlyScreen.Ui.Controls;

/// <summary>固定列索引切分（左 N / 右 M / 中间可滚）。</summary>
public readonly record struct FrozenColumnSplit(int LeftCount, int MiddleStart, int MiddleCount, int RightStart, int RightCount)
{
    public bool HasFrozen => LeftCount > 0 || RightCount > 0;
    public bool HasMiddle => MiddleCount > 0;
}

public static class FrozenColumns
{
    /// <summary>按列总数与左右固定计数切分；越界时钳制，保证中间至少 0 列。</summary>
    public static FrozenColumnSplit Split(int columnCount, int leftFrozen, int rightFrozen)
    {
        if (columnCount <= 0)
            return new FrozenColumnSplit(0, 0, 0, 0, 0);

        leftFrozen = Math.Clamp(leftFrozen, 0, columnCount);
        rightFrozen = Math.Clamp(rightFrozen, 0, columnCount - leftFrozen);

        // 左右占满时至少挤出一列给中间（若只有一列则不固定）
        if (leftFrozen + rightFrozen >= columnCount && columnCount > 0)
        {
            if (columnCount == 1)
            {
                leftFrozen = 0;
                rightFrozen = 0;
            }
            else
            {
                while (leftFrozen + rightFrozen >= columnCount)
                {
                    if (rightFrozen > 0) rightFrozen--;
                    else if (leftFrozen > 0) leftFrozen--;
                    else break;
                }
            }
        }

        var middleStart = leftFrozen;
        var middleCount = columnCount - leftFrozen - rightFrozen;
        var rightStart = leftFrozen + middleCount;
        return new FrozenColumnSplit(leftFrozen, middleStart, middleCount, rightStart, rightFrozen);
    }
}
