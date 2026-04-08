namespace TestCore;

public class Cat : Animal
{
    public Cat(string name) : base(name) { }

    public override string Speak() => "Meow!";

    public override void Move()
    {
        Console.WriteLine($"{Name} sneaks.");
    }
}
