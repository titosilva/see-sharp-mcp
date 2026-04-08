namespace TestCore;

public abstract class Animal : IAnimal
{
    public string Name { get; }

    protected Animal(string name)
    {
        Name = name;
    }

    public abstract string Speak();

    public virtual void Move()
    {
        Console.WriteLine($"{Name} moves.");
    }
}
