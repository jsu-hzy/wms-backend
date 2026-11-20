// 测试共用一个测试库：如果按类并行执行，一边在插数据、另一边的
// "行数不变"断言就会被别人的写入打断，表现为随机假失败。
// 代价是总耗时变长，换来的是可重复 —— 值得。
[assembly: CollectionBehavior(DisableTestParallelization = true)]
